using System.Net;
using Sufficit.Telephony.Panel.Showcase;

static class ProductShowcaseChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var clock = new FakeClock();
        var http = new FakeHttp { Body = """
            {"pages":[
              {"key":"sufficit-phone","title":"Sufficit Phone","summary":"Seu ramal.","url":"https://landing.sufficit.com.br/p/sufficit-phone/","icon":"https://landing.sufficit.com.br/p/sufficit-phone/product-icons/phone.png"},
              {"key":"bad-icon","title":"Icone ruim","summary":"x","url":"https://landing.sufficit.com.br/p/w/","icon":"javascript:alert(1)"},
              {"key":"insecure","title":"Sem TLS","summary":"x","url":"http://landing.sufficit.com.br/p/y/"},
              {"key":"script","title":"Script","summary":"x","url":"javascript:alert(1)"},
              {"key":"untitled","title":" ","summary":"x","url":"https://landing.sufficit.com.br/p/z/"}
            ]}
            """ };
        var showcase = new ProductShowcase(http, clock);
        var cards = await showcase.Cards(CancellationToken.None);
        check(cards.Count == 2 && cards[0].Key == "sufficit-phone", "Showcase keeps only titled https pages");
        check(cards[0].Icon == "https://landing.sufficit.com.br/p/sufficit-phone/product-icons/phone.png" && cards[1].Icon is null,
            "Showcase keeps only https icons");
        check(cards[0].Url == "https://landing.sufficit.com.br/p/sufficit-phone/?utm_source=sufficit-telephony-panel&utm_medium=product-card",
            "Showcase link names the panel as the source");
        await showcase.Cards(CancellationToken.None);
        check(http.Requests == 1, "Showcase is read once for all visitors within five minutes");
        clock.Now += TimeSpan.FromMinutes(6);
        http.Status = HttpStatusCode.ServiceUnavailable;
        check((await showcase.Cards(CancellationToken.None)).Count == 0 && http.Requests == 2, "Showcase failure shows no cards");
        http.Status = HttpStatusCode.OK; http.Body = "<html>";
        clock.Now += TimeSpan.FromMinutes(6);
        check((await showcase.Cards(CancellationToken.None)).Count == 0, "Showcase ignores a body that is not the list");
    }
}
