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
            var response = GeoService.Load(
                "rivers",
                i => (i.Tags.Contains("waterway", "river") || i.Tags.Contains("waterway", "stream")) &&
                     GeoHelper.TitleRu(i) != null,
                Constants.OsmSourcePath);

            // Притоки часто вложены в отношение главной реки, поэтому корневых отношений недостаточно
            var relations = response.AllRelations().Where(i => i.TitleRu() != null && (NotNull(i.Tags).Contains(new("waterway", "river")) || IsStream(i)));

            var memberWays = relations.SelectMany(
                relation =>
                {
                    var members = NotNull(relation.Members).Where(
                        i => (i.Role == null || i.Role == "main_stream") && i.Geo.Type == OsmGeoType.Way);

                    var geos = members.Select(
                        member =>
                        {
                            var geo = member.Geo;

                            // Название отношения надёжнее названий его частей
                            geo.SetTitleRu(NotNull(relation.TitleRu()));
                            var titleBe = relation.TitleBe();

                            if (titleBe != null)
                                geo.SetTitleBe(titleBe);

                            if (IsRiver(relation))
                                _riverIds.Add(geo.Id);

                            return (WayObject)geo;
                        });

                    return geos;
                }).DistinctBy(i => i.Id).ToList();

            var rootWays = response.RootWays.Where(i => i.TitleRu() != null).ToList();
            _riverIds.UnionWith(rootWays.Concat(memberWays).Where(IsRiver).Select(i => i.Id));

            var ways = rootWays.Concat(memberWays);
            var preFiltered = ways.Where(PreFilter).Select(PreFix);
            var rivers = GetMergedWays(preFiltered);
            var postFiltered = rivers.Where(PostFilter).Select(PostFix);

            // Водоток считается рекой, если хотя бы одна его часть - река
            var data = postFiltered
                .Select(i => i.ToEntryData(_riverIds.Contains(i.Id) ? EntryType.River : EntryType.Stream))
                .Where(BorderService.IsInside).ToSortedList();

            FileHelper.WriteData(Constants.RiversDataPath, data);
            return data;
        });
    }

    private static readonly HashSet<long> _riverIds = new();

    // "Чёрный ручей" - это ручей, даже если помечен как река
    private static bool IsRiver(GeoObject geo) =>
        NotNull(geo.Tags).Contains(new("waterway", "river")) &&
        !Regex.IsMatch(geo.TitleRu() ?? "", @"(^|\s)ручей(\s|$)", RegexOptions.IgnoreCase);

    private static bool IsStream(GeoObject geo) => NotNull(geo.Tags).Contains(new("waterway", "stream"));

    private static bool PreFilter(WayObject way)
    {
        var normTitle = NotNull(way.TitleRu()).ToLower().Replace("ё", "е");

        // Одиночный номер срезается позже: "Мурованка-1"
        var cleanTitle = TextHelper.StripNumber(TextHelper.StripParentheses(normTitle));

        // Технические названия: "1665-1", "П-1"
        if (cleanTitle.Length < 2 || Regex.IsMatch(cleanTitle, @"\d"))
            return false;

        if (normTitle == "ручай" ||
            normTitle == "ручей" ||
            normTitle.Contains("источник") ||
            normTitle.Contains("сброс") ||
            normTitle.Contains("канал") ||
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

        // Пограничные реки без name:ru, "белорусское / украинское"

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

        geo.SetTitleRu(Clean(Regex.Replace(titleRu, @"(?<=.)\s+ручей$", "", RegexOptions.IgnoreCase)));

        if (titleBe != null)
            geo.SetTitleBe(Clean(Regex.Replace(titleBe, @"(?<=.)\s+руч[ае]й$", "", RegexOptions.IgnoreCase)));

        return geo;
    }

    private static string Clean(string title) =>
        TextHelper.CapitalizeWords(TextHelper.StripNumber(TextHelper.StripDescriptor(TextHelper.StripParentheses(title))));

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
    /// Группы линий, связанных общими узлами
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
    /// Самый длинный путь по течению через связанные линии. Петли, протоки и ответвления отбрасываются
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

        // Самый длинный путь из каждого узла, итеративный поиск в глубину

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

                if (inProgress.Contains(targetId)) // Неверное направление линии даёт цикл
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

        if (ways.Any(i => _riverIds.Contains(i.Id)))
            _riverIds.Add(first.Id);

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
        var isRiver = _riverIds.Contains(id);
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
            {
                isRiver |= _riverIds.Contains(usedWay.Id);
                waysLeft.Remove(usedWay);
            }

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
            {
                isRiver |= _riverIds.Contains(usedWay.Id);
                waysLeft.Remove(usedWay);
            }

            if (waysLeft.Count == 0)
                break;
        }

        if (isRiver)
            _riverIds.Add(id);

        return new WayObject(id, nodes, first.Tags);
    }

    /// <summary>
    /// Ближе 5 км
    /// </summary>
    private static bool IsNear(NodeObject first, NodeObject second) =>
        Math.Abs(first.Latitude - second.Latitude) < 0.09 && // 5 / 55
        Math.Abs(first.Longitude - second.Longitude) < 0.075; // 5 / 65
}
