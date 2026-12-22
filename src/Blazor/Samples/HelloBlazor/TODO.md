# HelloBlazor TODO

Live: https://helloblazor.drawnui.net (Cloudflare Pages project `helloblazor-drawnui`). Publish: `dev\publish-helloblazor.ps1`
(builds from this repo's DrawnUI source until the next NuGet release, renames `_framework/dotnet.<hash>.js` after its
content and stamps the plain names index.html loads, then uploads).

Open, to sort with Nick (drawnui-hello-app rules):
- Rule 10, rest: images, fonts, shaders, Lottie and sprite files the app loads keep plain names and the zone lets browsers keep them
  4 hours, so a later publish can show old files to returning visitors. Give each a content-hash address.
- Rule 5, rest: browser Back closes a modal before the page (popups and pages are done).
- Rule 6: footer "· Publish N" counter.
- Rule 9: og:image 1200x630 capture, robots.txt, sitemap.xml, JSON-LD, llms.txt; submit the sitemap in Search Console.
- Deploy from CI instead of this PC.
- Phones: touch, the on-screen keyboard in the Editor, iPhone Safari.
