namespace Toponym.Cli;

using OsmDataKit;
using OsmDataKit.Logging;
using System.Text.RegularExpressions;

public static class PondService
{
    public static List<EntryData> Build()
    {
        return Logger.Success("Build ponds", () =>
        {
            var response = GeoService.Load(
                "ponds",
                i => i.Tags.Contains("water", "pond") && GeoHelper.TitleRu(i) != null,
                Constants.OsmSourcePath);

            Logger.Info("Filter & fix");

            var geos = response.RootWays.Concat<GeoObject>(response.RootRelations).ToList();
            var rejected = geos.Where(i => !Filter(i)).OrderBy(i => i.TitleRu()).ToList();
            BuildHtmlLinks(rejected);

            var filtered = geos.Where(Filter).Where(BorderService.IsAnyNodeInside);
            var data = filtered.Select(GetEntryData).ToSortedList();
            FileHelper.WriteData(Constants.PondsDataPath, data);
            return data;
        });
    }

    private const string TitleRuPattern = @"(?<=^|\s)(пруд|пруды|озеро|озёра|водохранилище)(?=\s|$)";
    private const string TitleBePattern = @"(?<=^|\s)(сажалка|саджалка|сажалкі|копанка|пруд|пруды|возера|вадасховішча)(?=\s|$)";

    private static bool Filter(GeoObject geo)
    {
        var titleRu = NotNull(geo.TitleRu());
        var normTitle = titleRu.ToLower().Replace("ё", "е");

        // Пруды с номерами и аббревиатурами - технические объекты
        if (Regex.IsMatch(normTitle, @"[\da-zєїґ/№]") ||
            Regex.IsMatch(titleRu, "[А-ЯЁ]{2}"))
            return false;

        if (normTitle.Contains("бассейн") ||
            normTitle.Contains("болото") ||
            normTitle.Contains("водоем") ||
            normTitle.Contains("выростной") ||
            normTitle.Contains("дамба") ||
            normTitle.Contains("дренаж") ||
            normTitle.Contains("залив") ||
            normTitle.Contains("запруда") ||
            normTitle.Contains("зимовал") ||
            normTitle.Contains("канавы") ||
            normTitle.Contains("карьер") ||
            normTitle.Contains("копан") || // копань, копанка
            normTitle.Contains("набережн") ||
            normTitle.Contains("пожарн") ||
            normTitle.Contains("разлив") ||
            normTitle.Contains("регулятор") ||
            normTitle.Contains("рыбхоз") ||
            normTitle.Contains("сажалка") ||
            normTitle.Contains("станци") ||
            normTitle.Contains("тепличн") ||
            normTitle.Contains("товарный") ||
            normTitle.Contains("торфяник") ||
            normTitle.Contains("шламо"))
            return false;

        var cleanTitle = Regex.Replace(normTitle, TitleRuPattern, "").Trim();

        if (cleanTitle == "" ||
            cleanTitle == "мох" ||
            cleanTitle == "москвич" ||
            cleanTitle == "новое панское" ||
            cleanTitle == "окопы" ||
            cleanTitle == "слез" ||
            cleanTitle == "снаряды" ||
            cleanTitle == "спиртзаводское" ||
            cleanTitle == "ставы" ||
            cleanTitle == "трест")
            return false;

        return true;
    }

    private static EntryData GetEntryData(GeoObject geo)
    {
        var titleRu = NotNull(geo.TitleRu());
        var titleBe = geo.TitleBe();

        // Многие озёра помечены как пруды
        var type = Regex.IsMatch(titleRu, "озеро|озёра", RegexOptions.IgnoreCase) ? EntryType.Lake : EntryType.Pond;

        titleRu = Clean(Regex.Replace(titleRu, TitleRuPattern, "", RegexOptions.IgnoreCase));

        if (titleRu == "Великикй Млын")
            titleRu = "Великий Млын";

        geo.SetTitleRu(titleRu);

        if (titleBe != null)
        {
            titleBe = Clean(Regex.Replace(titleBe, TitleBePattern, "", RegexOptions.IgnoreCase));

            if (titleBe.StartsWith('Ў'))
                titleBe = "У" + titleBe[1..];

            geo.SetTitleBe(titleBe);
        }

        return geo.ToEntryDataAsPoint(type);
    }

    private static string Clean(string title)
    {
        title = TextHelper.StripParentheses(title.Trim()).Trim(' ', '"', '«', '»');
        title = TextHelper.CapitalizeWords(title);
        return title.ToUpper()[0] + title[1..];
    }

    private static void BuildHtmlLinks(List<GeoObject> geos)
    {
        var html = "";

        for (var i = 0; i < geos.Count; i++)
            html += $"{i + 1}. <a href=\"https://" +
                    $"www.openstreetmap.org/{geos[i].Type.ToString().ToLower()}/{geos[i].Id}\" " +
                    $"target=\"_blank\">{geos[i].TitleRu()}</a><br>\n";

        File.WriteAllText(Constants.PondsRejectedHtmlPath, html);
    }
}
