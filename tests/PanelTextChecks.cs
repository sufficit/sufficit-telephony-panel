using System.Text.Json;
using Sufficit.Telephony.Panel.Localization;
using Sufficit.Telephony.Panel.Security;

static class PanelTextChecks
{
    public static void Run(Action<bool, string> check)
    {
        var first = new PanelText(); var second = new PanelText();
        check(first.Language == "pt-BR" && first["Full screen"] == "Tela cheia", "Portuguese (Brazil) is the default");
        check(first.Format("{0} observed channels", 3) == "3 canais observados", "Parameterized Portuguese message");
        check(first.ObservedFlows(1, 0) == "1 chamada observada", "One observed call uses singular");
        check(first.ObservedFlows(2, 0) == "2 chamadas observadas", "Multiple observed calls use plural");
        check(first.ObservedFlows(0, 1) == "1 canal sem correlação", "An uncorrelated channel is not a call");
        check(first.ObservedFlows(1, 2) == "1 chamada correlacionada · 2 canais sem correlação", "Mixed counts use independent forms");
        first.SetLanguage("en");
        check(first.ObservedFlows(1, 0) == "1 observed call", "One observed call in English");
        check(first.ObservedFlows(2, 1) == "2 correlated calls · 1 uncorrelated channel", "Mixed counts in English");
        check(first["Full screen"] == "Full screen", "English is available on request");
        check(second.Language == "pt-BR", "Language is isolated per circuit");
        first.SetLanguage("invalid");
        check(first.Language == "pt-BR", "Unknown language falls back to Portuguese (Brazil)");
        first.SetLanguage("en");
        check(first.Observed("Registrado no evento") == "Registered in event", "Legacy status translated without changing evidence");
        check(first.Observed("2 canal(is) observado(s)") == "2 observed channels", "Legacy channel count translated");
        check(first.Observed("PJSIP/6007") == "PJSIP/6007", "Identifiers are not translated");
        check(PanelReturnUrl.Validate("/board?q=6007&text=peers", "") == "/board?q=6007&text=peers", "English route is an allowed login return");
        using var stream = typeof(PanelText).Assembly.GetManifestResourceStream("Sufficit.Telephony.Panel.Localization.Portuguese.json")!;
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        foreach (var pair in entries)
        {
            var english = System.Text.CompositeFormat.Parse(pair.Key);
            var portuguese = System.Text.CompositeFormat.Parse(pair.Value);
            check(english.MinimumArgumentCount == portuguese.MinimumArgumentCount, "Translation placeholders match: " + pair.Key);
        }
    }
}
