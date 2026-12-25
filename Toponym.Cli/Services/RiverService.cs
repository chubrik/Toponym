namespace Toponym.Cli;

using OsmDataKit;
using OsmDataKit.Logging;
using OsmSharp;
using System.Text.RegularExpressions;

public static class RiverService
{
    public static List<EntryData> Build()
    {
        return Logger.Success("Build rivers", () =>
        {
            //var response = OsmService.Get("rivers",
            //    i => (i.Tags.Contains("water", "river") ||
            //          i.Tags.Contains("waterway", "river") ||
            //          i.Tags.Contains("water", "riverbank") ||
            //          i.Tags.Contains("waterway", "riverbank") ||
            //          i.Tags.Contains("waterway", "stream")) &&
            //         GeoHelper.TitleRu(i) != null);

            var response = GeoService.Load(
                "rivers",
                i => i.Tags.Contains("waterway", "river") && GeoHelper.TitleRu(i) != null,
                Constants.OsmSourcePath);

            // Tributaries are often nested into the relation of the main river, so roots are not enough
            var relations = response.AllRelations().Where(
                i => i.TitleRu() != null && NotNull(i.Tags).Contains(new("waterway", "river")));

            var memberWays = relations.SelectMany(
                relation =>
                {
                    var members = NotNull(relation.Members).Where(
                        i => (i.Role == null || i.Role == "main_stream") && i.Geo.Type == OsmGeoType.Way);

                    var geos = members.Select(
                        member =>
                        {
                            var geo = member.Geo;

                            // The relation title is more reliable than titles of its parts
                            geo.SetTitleRu(NotNull(relation.TitleRu()));
                            var titleBe = relation.TitleBe();

                            if (titleBe != null)
                                geo.SetTitleBe(titleBe);

                            return (WayObject)geo;
                        });

                    return geos;
                }).DistinctBy(i => i.Id);

            var ways = response.RootWays.Where(i => i.TitleRu() != null).Concat(memberWays);
            var preFiltered = ways.Where(PreFilter).Select(PreFix);
            var rivers = GetMergedWays(preFiltered);
            var postFiltered = rivers.Where(PostFilter).Select(PostFix);
            var data = postFiltered.Select(i => i.ToEntryData(EntryType.River)).Where(BorderService.IsInside).ToSortedList();
            FileHelper.WriteData(Constants.RiversDataPath, data);
            return data;
        });
    }

    private static bool PreFilter(WayObject way)
    {
        var normTitle = NotNull(way.TitleRu()).ToLower().Replace("ё", "е");

        if (normTitle.Contains("канал") ||
            normTitle.Contains("канава") ||
            normTitle.Contains("огород") ||
            normTitle.Contains("перекоп") ||
            normTitle.Contains("протока") ||
            normTitle.Contains("русло") ||
            normTitle.Contains("сажилка") ||
            normTitle.Contains("система") ||
            normTitle.Contains("старица") ||
            normTitle.Contains("староречье"))
            return false;

        return true;
    }

    private static T PreFix<T>(T geo) where T : GeoObject
    {
        var titleRu = NotNull(geo.TitleRu());
        var titleBe = geo.TitleBe();

        if (titleRu == "Западная Березина")
        {
            titleRu = "Березина";
            titleBe = "Бярэзіна";
        }

        // Border rivers without name:ru, "belarusian / ukrainian"

        if (titleRu == "Гарынь / Горинь")
        {
            titleRu = "Горынь";
            titleBe = "Гарынь";
        }

        if (titleRu == "Нямыльня - Немильня")
        {
            titleRu = "Немыльня";
            titleBe = "Нямыльня";
        }

        if (titleRu == "Рыта / Рита")
        {
            titleRu = "Рита";
            titleBe = "Рыта";
        }

        if (titleRu == "Стыр / Стир")
        {
            titleRu = "Стырь";
            titleBe = "Стыр";
        }

        if (titleRu == "Лесовая Речка")
        {
            titleRu = "Льва";
            titleBe = "Льва";
        }

        if (titleBe == "Вірская вуліца")
            titleBe = "Вір";

        geo.SetTitleRu(Clean(titleRu));

        if (titleBe != null)
            geo.SetTitleBe(Clean(titleBe));

        return geo;
    }

    private static string Clean(string title) =>
        TextHelper.CapitalizeWords(TextHelper.StripDescriptor(TextHelper.StripParentheses(title)));

    private static readonly HashSet<long> _badIds =
        new()
        {
            379337559, // Млиновая речка (Староречье)
        };

    private static bool PostFilter(WayObject way)
    {
        if (_badIds.Contains(way.Id))
            return false;

        return true;
    }

    private static T PostFix<T>(T geo) where T : GeoObject => geo;

    private static List<WayObject> GetMergedWays(IEnumerable<WayObject> ways)
    {
        var groups = ways.GroupBy(i => NotNull(i.TitleRu()).ToLower().Replace('ё', 'е'));
        var rivers = new List<WayObject>();

        foreach (var group in groups)
        {
            var waysLeft = GetComponents(group.DistinctBy(i => i.Id).ToList()).Select(GetMainStream).ToList();

            while (waysLeft.Count > 0)
            {
                var river = GetMergedWay(waysLeft);
                rivers.Add(river);
            }
        }

        return rivers;
    }

    /// <summary>
    /// Groups of ways connected by common nodes
    /// </summary>
    private static List<List<WayObject>> GetComponents(List<WayObject> ways)
    {
        var parents = Enumerable.Range(0, ways.Count).ToArray();
        var nodeOwners = new Dictionary<long, int>();

        int Find(int index)
        {
            while (parents[index] != index)
                index = parents[index] = parents[parents[index]];

            return index;
        }

        for (var i = 0; i < ways.Count; i++)
            foreach (var node in NotNull(ways[i].Nodes))
                if (nodeOwners.TryGetValue(node.Id, out var owner))
                    parents[Find(i)] = Find(owner);
                else
                    nodeOwners.Add(node.Id, i);

        return Enumerable.Range(0, ways.Count).GroupBy(Find).Select(i => i.Select(j => ways[j]).ToList()).ToList();
    }

    /// <summary>
    /// The longest downstream path through connected ways. Loops, side channels and spurs are dropped
    /// </summary>
    private static WayObject GetMainStream(List<WayObject> ways)
    {
        if (ways.Count == 1)
            return ways[0];

        var nodes = new Dictionary<long, NodeObject>();
        var edges = new Dictionary<long, Dictionary<long, (double Length, WayObject Way)>>();

        foreach (var way in ways)
        {
            var wayNodes = NotNull(way.Nodes);

            for (var i = 0; i < wayNodes.Count; i++)
            {
                var node = wayNodes[i];
                nodes[node.Id] = node;

                if (!edges.ContainsKey(node.Id))
                    edges.Add(node.Id, new());

                if (i > 0 && wayNodes[i - 1].Id != node.Id)
                    edges[wayNodes[i - 1].Id][node.Id] = (GetDistance(wayNodes[i - 1], node), way);
            }
        }

        // Longest path from each node, iterative depth-first search

        var lengths = new Dictionary<long, double>();
        var nexts = new Dictionary<long, long?>();
        var inProgress = new HashSet<long>();

        foreach (var startId in edges.Keys)
        {
            if (lengths.ContainsKey(startId))
                continue;

            var stack = new Stack<(long Id, IEnumerator<long> Targets)>();

            void Enter(long id)
            {
                inProgress.Add(id);
                lengths[id] = 0;
                nexts[id] = null;
                stack.Push((id, edges[id].Keys.GetEnumerator()));
            }

            void Relax(long id, long targetId)
            {
                var length = edges[id][targetId].Length + lengths[targetId];

                if (length > lengths[id])
                {
                    lengths[id] = length;
                    nexts[id] = targetId;
                }
            }

            Enter(startId);

            while (stack.Count > 0)
            {
                var (id, targets) = stack.Peek();

                if (!targets.MoveNext())
                {
                    inProgress.Remove(id);
                    stack.Pop();

                    if (stack.Count > 0)
                        Relax(stack.Peek().Id, id);

                    continue;
                }

                var targetId = targets.Current;

                if (inProgress.Contains(targetId)) // Wrong way direction makes a cycle
                    continue;

                if (lengths.ContainsKey(targetId))
                    Relax(id, targetId);
                else
                    Enter(targetId);
            }
        }

        var firstId = lengths.MaxBy(i => i.Value).Key;
        var first = edges[firstId][NotNull(nexts[firstId])].Way;
        var streamNodes = new List<NodeObject>();

        for (long? id = firstId; id != null; id = nexts[id.Value])
            streamNodes.Add(nodes[id.Value]);

        return new WayObject(first.Id, streamNodes, first.Tags);
    }

    private static double GetDistance(NodeObject first, NodeObject second)
    {
        var latitude = (first.Latitude - second.Latitude) * 111.2;
        var longitude = (first.Longitude - second.Longitude) * 111.2 * Math.Cos(first.Latitude * Math.PI / 180);
        return Math.Sqrt(latitude * latitude + longitude * longitude);
    }

    private static WayObject GetMergedWay(List<WayObject> waysLeft)
    {
        var first = waysLeft[0];
        var id = first.Id;
        var nodes = NotNull(first.Nodes).ToList();
        waysLeft.Remove(first);

        // Пристыкованные отрезки

        var repeat = true;

        while (repeat)
        {
            repeat = false;
            var usedWays = new List<WayObject>();

            foreach (var way in waysLeft)
            {
                var wayNodes = NotNull(way.Nodes);

                if (wayNodes[0].Id == nodes[^1].Id)
                {
                    nodes.AddRange(wayNodes.Skip(1));
                    usedWays.Add(way);
                    repeat = true;
                }
                else if (wayNodes[^1].Id == nodes[0].Id)
                {
                    nodes.InsertRange(0, wayNodes.Take(wayNodes.Count - 1));
                    usedWays.Add(way);
                    id = way.Id;
                    repeat = true;
                }
            }

            foreach (var usedWay in usedWays)
                waysLeft.Remove(usedWay);

            if (waysLeft.Count == 0)
                break;
        }

        // Близкие отрезки

        repeat = true;

        while (repeat)
        {
            repeat = false;
            var usedWays = new List<WayObject>();

            foreach (var way in waysLeft)
            {
                var wayNodes = NotNull(way.Nodes);

                if (IsNear(wayNodes[0], nodes[^1]))
                {
                    nodes.AddRange(wayNodes);
                    usedWays.Add(way);
                    repeat = true;
                }
                else if (IsNear(wayNodes[^1], nodes[0]))
                {
                    nodes.InsertRange(0, wayNodes);
                    usedWays.Add(way);
                    id = way.Id;
                    repeat = true;
                }
            }

            foreach (var usedWay in usedWays)
                waysLeft.Remove(usedWay);

            if (waysLeft.Count == 0)
                break;
        }

        return new WayObject(id, nodes, first.Tags);
    }

    /// <summary>
    /// Ближе 5 км
    /// </summary>
    private static bool IsNear(NodeObject first, NodeObject second) =>
        Math.Abs(first.Latitude - second.Latitude) < 0.09 && // 5 / 55
        Math.Abs(first.Longitude - second.Longitude) < 0.075; // 5 / 65
}
