namespace Toponym.Cli;

using OsmDataKit;
using OsmDataKit.Logging;
using OsmSharp;
using System.Text.RegularExpressions;

public static class LocalityService
{
    public static List<EntryData> Build()
    {
        return Logger.Success("Build localities", () =>
        {
            var response = GeoService.Load(
                "localities",
                i => i.Tags.Contains("place", "locality") &&
                GeoHelper.TitleRu(i) != null,
                Constants.OsmSourcePath);

            Logger.Info("Filter & fix");

            var filtered = response.RootObjects().Where(Filter).Select(Fix).ToList();
            var data = filtered.Select(GetEntryData).Where(BorderService.IsInside).ToSortedList();
            FileHelper.WriteData(Constants.LocalitiesDataPath, data);
            return data;
        });
    }

    private static bool Filter(GeoObject geo)
    {
        var normRu = NotNull(geo.TitleRu()).ToLower();

        // Одиночный номер срезается позже: "Студенка 2", "1-е Олтушки"
        var cleanRu = TextHelper.StripNumber(TextHelper.StripParentheses(normRu));

        if (Regex.IsMatch(cleanRu, @"[\da-zєїґ/]"))
            return false;

        if (normRu.Contains("аэродром") ||
            normRu.Contains("бывш") ||
            normRu.Contains("заброшен") ||
            normRu.Contains("квартал") ||
            normRu.Contains("кольцо") ||
            normRu.Contains("месторождение") ||
            normRu.Contains("перекрёсток") ||
            normRu.Contains("шоссе") ||
            normRu.StartsWith("место ") ||
            normRu.EndsWith(" завод") ||
            normRu.Contains("жкх") ||
            normRu.Contains("спутник") ||
            normRu.Contains("лагель") ||
            normRu.Contains("лагерь") ||
            normRu.Contains("лесничество") ||
            normRu.Contains("сооружения") ||
            normRu.Contains("санаторий") ||
            normRu.Contains("торф.") ||
            normRu == "кирпичный завод" ||
            normRu == "рэдки алёс" ||
            normRu == "тросцянец")
            return false;

        return true;
    }

    private static GeoObject Fix(GeoObject geo)
    {
        var titleRu = NotNull(geo.TitleRu());

        var match1 = Regex.Match(titleRu, @"^ур(очище|\.)(.+)$", RegexOptions.IgnoreCase);

        if (match1.Success)
            titleRu = match1.Groups[2].Value.Trim();

        titleRu = Clean(titleRu);

        if (titleRu == "Годовщина" && geo.TitleBe() == "Пятая Гадавіна")
            titleRu = "Пятая Годовщина";

        if (titleRu == "Зяцьки")
            titleRu = "Зятьки";

        if (titleRu == "Папараць")
            titleRu = "Папороть";

        if (titleRu == "Сорочын")
            titleRu = "Сорочин";

        if (titleRu == "Хоцяновичи")
            titleRu = "Хотяновичи";

        if (titleRu == "Чорнае")
            titleRu = "Чёрное";

        geo.SetTitleRu(titleRu);

        // TitleBe

        var titleBe = geo.TitleBe();

        if (titleBe != null)
        {
            var match3 = Regex.Match(titleBe, @"^(у|ў)рочыш.а (.+)$", RegexOptions.IgnoreCase);

            if (match3.Success)
                titleBe = match3.Groups[2].Value;

            titleBe = Clean(titleBe);

            if (titleBe == "Караутка")
                titleBe = "Караўтка";

            if (titleBe == "Наумоўшчына")
                titleBe = "Навумаўшчына";

            if (titleBe == "Черное")
                titleBe = "Чорнае";

            geo.SetTitleBe(titleBe);
        }

        return geo;
    }

    private static string Clean(string title)
    {
        title = TextHelper.StripParentheses(title).Trim('«', '»', '"');
        title = TextHelper.StripNumber(TextHelper.StripDescriptor(title));
        return TextHelper.CapitalizeWords(title);
    }

    private static EntryData GetEntryData(GeoObject geo)
    {
        var geoType = geo.Type;

        return geoType switch
        {
            OsmGeoType.Node => EntryHelper.GetData(
                NotNull(geo.TitleRu()), geo.TitleBe(), EntryType.Locality, ((NodeObject)geo).Location),
            OsmGeoType.Way => ((WayObject)geo).ToEntryDataAsPoint(EntryType.Locality),
            OsmGeoType.Relation => ((RelationObject)geo).ToEntryDataAsPoint(EntryType.Locality),
            _ => throw new ArgumentOutOfRangeException(nameof(geo)),
        };
    }
}
