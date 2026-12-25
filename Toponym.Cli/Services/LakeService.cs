namespace Toponym.Cli;

using OsmDataKit;
using OsmDataKit.Logging;
using System.Text.RegularExpressions;

public static class LakeService
{
    public static List<EntryData> Build()
    {
        return Logger.Success("Build lakes", () =>
        {
            var response = GeoService.Load(
                "lakes",
                i => i.Tags.Contains("water", "lake") && GeoHelper.TitleRu(i) != null,
                Constants.OsmSourcePath);

            Logger.Info("Filter & fix");
#if DEBUG
            var rejectedWays = response.RootWays.Where(i => !Filter(i)).OrderBy(i => i.TitleRu()).ToList();
            var rejectedRelations = response.RootRelations.Where(i => !Filter(i)).OrderBy(i => i.TitleRu()).ToList();
#endif
            var filteredWays = response.RootWays.Where(Filter).Where(BorderService.IsAnyNodeInside).Select(Fix).OrderBy(i => i.TitleRu());
            var filteredRelations = response.RootRelations.Where(Filter).Where(BorderService.IsAnyNodeInside).Select(Fix).OrderBy(i => i.TitleRu());
            var wayData = filteredWays.Select(i => i.ToEntryDataAsPoint(EntryType.Lake));
            var relData = filteredRelations.Select(i => i.ToEntryDataAsPoint(EntryType.Lake));
            var data = relData.Concat(wayData).ToSortedList();
            FileHelper.WriteData(Constants.LakesDataPath, data);
            return data;
        });
    }

    private static bool Filter(GeoObject geo)
    {
        var normTitle = NotNull(geo.TitleRu()).ToLower().Replace("ё", "е");

        if (Regex.IsMatch(normTitle, @"[a-zєїґ/№]"))
            return false;

        if (geo.Id == 25183775 || // Медведки-1 - три озера рядом
            geo.Id == 25183457) // Медведки-3
            return false;

        if (normTitle.Contains("аэропорт") ||
            normTitle.Contains("залив") ||
            normTitle.Contains("им.") ||
            normTitle.Contains("карьер") ||
            normTitle.Contains("пруд") ||
            normTitle == "велике голубе озеро" ||
            normTitle.Contains("божье око") ||
            normTitle.Contains("вдхр") ||
            normTitle.Contains("водохранилище") ||
            normTitle.Contains("городск") ||
            normTitle.Contains("искусственн") ||
            normTitle.Contains("плянта-"))
            return false;

        return true;
    }

    private static T Fix<T>(T geo) where T : GeoObject
    {
        var titleRu = NotNull(geo.TitleRu());
        var titleBe = geo.TitleBe();

        titleRu = Clean(Regex.Replace(titleRu,
            @"(?<=^|\s)(оз\.?|озеро|озёра)(?=\s|$)|^оз\.", "", RegexOptions.IgnoreCase));

        if (titleBe != null)
            titleBe = Clean(Regex.Replace(titleBe,
                @"(?<=^|\s)(воз(\s?\.)?|возера|возеро|озеро|азёры)(?=\s|$)|^воз\.", "", RegexOptions.IgnoreCase));

        if (titleBe == "Плоское")
            titleBe = "Плоскае";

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
}
