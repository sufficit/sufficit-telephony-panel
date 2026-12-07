using System.Text.Json;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Tools;

internal static class FopRulesChecks
{
    public static void Run(Action<bool, string> check)
    {
        var catalog = JsonSerializer.Deserialize<BoardConfiguration>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fop-board-rules.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        catalog.Validate();
        check(catalog.Rules.Length == 14 && catalog.Rules.Sum(r => r.Patterns.Length) == 148, "FOP trunk catalog includes the migrated PJSIP channels");
        check(catalog.Rules.Single(r => r.Label == "INBOUND").Patterns.Length == 48, "Inbound is not truncated at old 32 limit");
        check(catalog.Rules.All(r => r.Kind == "trunk" && r.Node == "" && r.Enabled), "All source trunk groups enabled on every node");
        string? Match(string key) => catalog.Rules.FirstOrDefault(r => BoardRuleEngine.Matches(r, key, "google-voip"))?.Label;
        check(Match("SIP/in-dtr-67") == "DATORA", "Specific incoming group wins over fallback");
        check(Match("SIP/outdtr01") == "DATORA", "Outbound trunk of a carrier shares the carrier card");
        check(Match("PJSIP/xep-d64e8b18e42ef111aa58f26e44c3a574") == "DATORA", "PJSIP interconnection of the carrier shares the card");
        check(Match("PJSIP/xep-65f535a8a9b345d6816363ce4266e668") == "TIP", "TIP PJSIP ingress uses the existing carrier card");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-8f528b18e42ef111aa58f26e44c3a574-0000e2a9", true)) == "TIP", "TIP PJSIP egress channels use the carrier card");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-cd2e8582c6f1f111a256f26e44c3a574-0000e2a9", true)) == "FLUX", "Flux PJSIP ingress channels use the carrier card");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-3643aa83d3f1f111a256f26e44c3a574-0000e2a9", true)) == "FLUX", "Flux-02 PJSIP ingress channels share the Flux card");
        check(Match("PJSIP/xep-83e3c803cef1f111a256f26e44c3a574") == "GTGI" && Match("PJSIP/xep-88a0610acbf1f111a256f26e44c3a574") == "GTGI", "Both GTGI PJSIP ingress endpoints share the carrier card");
        check(Match("SIP/out-flux") == "FLUX" && Match("SIP/out-tipbrasil") == "TIP", "Carrier outbound trunks leave the generic outbound card");
        check(Match("SIP/out-eai") == "OUTBOUND", "Outbound-only carriers stay in OUTBOUND");
        check(Match("SIP/in-new-provider") == "INBOUND", "Inbound stem made explicit");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-6cebf034daf1f111a256f26e44c3a574-0000e2f7", true)) == "INBOUND", "Pantanal PJSIP ingress uses the existing inbound group");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-ff3d02a5dbf1f111a256f26e44c3a574-0000e301", true)) == "INBOUND", "Fonetalk PJSIP ingress uses the existing inbound group");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-079fcff3def1f111a256f26e44c3a574-0000e301", true)) == "INBOUND", "Reverhost PJSIP ingress uses the existing inbound group");
        check(Match(BoardRuleEngine.EndpointKey("PJSIP/xep-343339c3dcf1f111a256f26e44c3a574-0000e301", true)) == "IN-DIRECTCALL", "DirectCall PJSIP ingress uses the existing carrier card");
        check(Match("SIP/out-new-provider") == "OUTBOUND", "Outbound stem made explicit");
        check(Match("PJSIP/gateway-whatsapp-quepasa-inbound") == "WHATSAPP", "WhatsApp PJSIP retained");
        check(Match("IAX2/dundi-internal") == "GATEWAYS", "IAX2 gateway retained");
        check(Match("PJSIP/in-dtr-67") is null, "No invented protocol conversion");
        check(Match("SIP/mixed-marvin-upbytes") == "INBOUND", "Source-order overlap documented as first match");
        var merged = FopRuleCatalog.Merge(new(), catalog);
        check(FopRuleCatalog.Merge(merged, catalog).Rules.Length == 14, "Re-import is idempotent");
        var userRule = new BoardRule { Label = "Internal hide", Kind = "hidden", Patterns = ["Local/internal-*"] };
        var existing = new BoardConfiguration { Rules = [userRule], ShowUnmatched = false };
        var preserved = FopRuleCatalog.Merge(existing, catalog);
        check(preserved.Rules[0] == userRule && !preserved.ShowUnmatched, "User rules and unmatched preference preserved");
        var conflict = false;
        try { FopRuleCatalog.Merge(new BoardConfiguration { Rules = [catalog.Rules[0] with { Patterns = ["SIP/custom"] }] }, catalog); }
        catch (InvalidOperationException) { conflict = true; }
        check(conflict, "Conflicting existing rule is not replaced");
        var many = new BoardConfiguration { Rules = [userRule with { Patterns = Enumerable.Range(0, 64).Select(i => "SIP/test-" + i).ToArray() }] };
        many.Validate(); check(true, "64 patterns supported");
        var excessive = false;
        try { (many with { Rules = [userRule with { Patterns = Enumerable.Range(0, 65).Select(i => "SIP/test-" + i).ToArray() }] }).Validate(); }
        catch (InvalidOperationException) { excessive = true; }
        check(excessive, "65 patterns rejected");
        var extracted = FopRuleCatalog.Extract("writer.WriteLine(\"user=private-value\"); private void writeTrunks(StreamWriter writer) { writer.WriteLine($\"[GATEWAYS]\"); writer.WriteLine($\"type=trunk\"); writer.WriteLine($\"label=GATEWAYS\"); writer.WriteLine($\"channel=IAX2/dundi-internal\"); writer.WriteLine($\"context=default\"); }");
        check(extracted.Rules.Single().Patterns.SequenceEqual(new[] { "IAX2/dundi-internal" }), "Extractor excludes users and dialplan context");
    }
}
