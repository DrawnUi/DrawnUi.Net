# HelloBlazor TODO

Live: https://helloblazor.drawnui.net (Cloudflare Pages project `helloblazor-drawnui`, uploaded from a local
`dotnet publish -c Release` with `npx wrangler@4 pages deploy <publish>/wwwroot --project-name helloblazor-drawnui --branch master`).

Open, to sort with Nick (drawnui-hello-app rules):
- Rule 10: images, fonts, shaders, Lottie and sprite files load under plain names and the zone lets browsers keep them
  4 hours, so a later publish can show old files to returning visitors. Give each a content-hash address.
- Rule 5: the open page lives in the URL hash (#/images), deep links open it, browser Back closes popup, modal, page.
- Rule 6: footer "· Publish N" counter.
- Rule 9: og:image 1200x630 capture, robots.txt, sitemap.xml, JSON-LD, llms.txt; submit the sitemap in Search Console.
- Deploy from CI instead of this PC.
- Phones: touch, the on-screen keyboard in the Editor, iPhone Safari.
