namespace Toponym.Cli;

using OsmDataKit;
using OsmDataKit.Logging;
using OsmSharp;
using System.Text.RegularExpressions;

public static class WaterService
{
    public static List<EntryData> Build()
    {
        return Logger.Success("Build waters", () =>
        {
            var response = GeoService.Load(
                "waters",
                i => i.Tags.Contains("natural", "water") &&
                     !i.Tags.Contains("water", "lake") &&
                     !i.Tags.Contains("water", "pond") &&
                     !i.Tags.Contains("water", "river") &&
                     !i.Tags.Contains("waterway", "river") &&
                     !i.Tags.Contains("water", "riverbank") &&
                     !i.Tags.Contains("waterway", "riverbank") &&
                     !i.Tags.Contains("waterway", "stream") &&
                     GeoHelper.TitleRu(i) != null,
                Constants.OsmSourcePath);

            Logger.Info("Filter & fix");

            var rejectedWays = response.RootWays.Where(i => !Filter(i)).OrderBy(i => i.TitleRu()).ToList();
            var rejectedRelations = response.RootRelations.Where(i => !Filter(i)).OrderBy(i => i.TitleRu()).ToList();
            BuildHtmlLinks(rejectedWays, rejectedRelations);

            var filteredWays = response.RootWays.Where(Filter).Where(BorderService.IsAnyNodeInside).Select(Fix).OrderBy(i => i.TitleRu());
            var filteredRelations = response.RootRelations.Where(Filter).Where(BorderService.IsAnyNodeInside).Select(Fix).OrderBy(i => i.TitleRu());
            var wayData = filteredWays.Select(i => i.ToEntryDataAsPoint(EntryType.Lake));
            var relData = filteredRelations.Select(i => i.ToEntryDataAsPoint(EntryType.Lake));
            var data = wayData.Concat(relData).ToSortedList();
            FileHelper.WriteData(Constants.WatersDataPath, data);
            return data;
        });
    }

    #region Filter

    private static readonly long[] _rejectedWayIds = new long[] {
        25194001, // Старое
        249415390, // Новое
    };

    private static bool Filter(GeoObject geo)
    {
        var normTitle = NotNull(geo.TitleRu()).ToLower().Replace("ё", "е");

        if (Regex.IsMatch(normTitle, @"[a-zєїґ/№]"))
            return false;

        if (normTitle == "бас." ||
            normTitle == "аквадром" ||
            normTitle == "купель" ||
            normTitle.Contains("амфитеатр") ||
            normTitle.Contains("брод.") ||
            normTitle.Contains("болото") ||
            normTitle.Contains("водохрон") ||
            normTitle.Contains("залив") ||
            normTitle.Contains("заток") ||
            normTitle.Contains("затон") ||
            normTitle.Contains("испарител") ||
            normTitle.Contains("канал") ||
            normTitle.Contains("линза") ||
            normTitle.Contains("наследие") ||
            normTitle.Contains("площадка") ||
            normTitle.Contains("пожарн") ||
            normTitle.Contains("поляна") ||
            normTitle.Contains("пруд") ||
            normTitle.Contains("русло") ||
            normTitle.Contains("система") ||
            normTitle.Contains("скульптур") ||
            normTitle.Contains("старица") ||
            normTitle.StartsWith("ров ") ||
            normTitle.Contains("басейн") ||
            normTitle.Contains("бассейн") ||
            normTitle == "болото" ||
            normTitle == "вода" ||
            normTitle.Contains("водоем") ||
            normTitle.Contains("водонапор") ||
            normTitle.Contains("водоотвод") ||
            normTitle.Contains("водоподвод") ||
            normTitle == "гребной канал" ||
            normTitle == "дамба" ||
            normTitle.Contains("днепр") ||
            normTitle.Contains("зап.двина") ||
            normTitle == "канава" ||
            normTitle == "канавы" ||
            normTitle.Contains("карьер") ||
            normTitle.Contains("колодец") ||
            normTitle.Contains("кошанк") ||
            normTitle.Contains("мелиора") || // мелиоративный
            normTitle.Contains("набережн") ||
            normTitle.Contains("неман") ||
            normTitle == "овраг" ||
            normTitle == "озеро" ||
            normTitle.Contains("отст.") ||
            normTitle.Contains("отстойник") ||
            normTitle.Contains("пляж") ||
            normTitle.StartsWith("пруд ") ||
            normTitle.Contains("припять") ||
            normTitle == "пруд" ||
            normTitle == "птичь" ||
            normTitle.Contains("разлив") ||
            normTitle.Contains("рыбхоз") ||
            normTitle.Contains("сажалк") ||
            normTitle.Contains("сажелк") ||
            normTitle.Contains("скважин") ||
            normTitle.Contains("снаряд") ||
            normTitle == "сож" ||
            normTitle.Contains("фантан") ||
            normTitle.Contains("фильтрац") ||
            normTitle.Contains("фонтан") ||
            normTitle.Contains("юбилей"))
            return false;

        if (geo.Type == OsmGeoType.Way && _rejectedWayIds.Any(i => i == geo.Id))
            return false;

        return true;
    }

    #endregion

    private static T Fix<T>(T geo) where T : GeoObject
    {
        var titleRu = Clean(Regex.Replace(NotNull(geo.TitleRu()),
            @"(?<=^|\s)(озеро|озёра|искусственное|водохранилище|вдхр\.|водохр\.)(?=\s|$)|^о\.|^оз\.", "", RegexOptions.IgnoreCase));

        var titleBe = geo.TitleBe();

        if (titleBe != null)
            titleBe = Clean(Regex.Replace(titleBe,
                @"(?<=^|\s)(воз\.|возера|возер|озеро|штучнае|вадасховішча|вадасховішчы|вдсх\.|удхр\.)(?=\s|$)|^воз\.", "", RegexOptions.IgnoreCase));

        if (titleRu[0] == titleRu.ToLower()[0])
            titleRu = titleRu.ToUpper()[0] + titleRu[1..];

        geo.SetTitleRu(titleRu);

        if (titleBe != null)
            geo.SetTitleBe(titleBe);

        return geo;
    }

    private static string Clean(string title)
    {
        title = TextHelper.StripParentheses(title.Trim()).Trim(' ', '"', '«', '»');
        return TextHelper.CapitalizeWords(TextHelper.StripNumber(title));
    }

    private static void BuildHtmlLinks(List<WayObject> ways, List<RelationObject> relations)
    {
        var html = "";

        for (var i = 0; i < relations.Count; i++)
            html += $"{i + 1}. <a href=\"https://" +
                    $"www.openstreetmap.org/relation/{relations[i].Id}\" " +
                    $"target=\"_blank\">{relations[i].TitleRu()}</a><br>\n";

        for (var i = 0; i < ways.Count; i++)
            html += $"{i + 1 + relations.Count}. <a href=\"https://" +
                    $"www.openstreetmap.org/way/{ways[i].Id}\" " +
                    $"target=\"_blank\">{ways[i].TitleRu()}</a><br>\n";

        File.WriteAllText(Constants.WatersRejectedHtmlPath, html);
    }
}
