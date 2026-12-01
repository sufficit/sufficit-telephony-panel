# Product cards on the sign-in page

Owner's request (2026-11-30): give the Sufficit landing pages more exposure on the public pages of
our products.

- The sign-in page (shown after sign-out, a denied or failed sign-in) lists one card per product
  under "Sufficit products". Not shown inside the Hermes embed.
- `Showcase/ProductShowcase` reads `GET /api/public/showcase` from the landing pages service
  (`Panel:LandingPages`, default `https://landing.sufficit.com.br`), at most once every five
  minutes for all visitors. Only titled `https` entries are kept; a failure shows no cards.
- Each card shows the product icon when the list brings one (`https` only).
- Links open in a new tab with `utm_source=sufficit-telephony-panel&utm_medium=product-card`.

Validation: `dotnet run --project tests/Panel.Tests.csproj` passed 1755 checks, including
`ProductShowcaseChecks`; the page was rendered locally at 1280 px and 390 px against the
production list (five cards, no horizontal overflow).

Limitation: anonymous page loads are sent straight to Identity (`AutoSignIn`), so most visitors
only see the cards after signing out or when access is refused.
