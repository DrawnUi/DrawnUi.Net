// SEO Pre-render (dev\publish-blazor-site.ps1): a pre-rendered page names its route (<meta name="dui-route">) and every
// exported route's page folder (#dui-pages); MainPage reads both to open the page and to write clean addresses.
window.helloPages = () => ({
    route: document.querySelector('meta[name="dui-route"]')?.content || '',
    pages: document.getElementById('dui-pages')?.textContent || '{}',
});
// the loading screen and the page's static copy go with the app's first drawn frame
window.helloLoaderDone = () => { document.querySelector('.loader')?.remove(); document.getElementById('dui-static')?.remove(); };
// the tab title of the shown screen: its own title, else (home) the site's home title, else the app's title
const helloHomeTitle = document.querySelector('meta[name="dui-route"]') || location.hash.length > 1 ? null : document.title;
window.helloTitle = (title, fallback) => { document.title = title || helloHomeTitle || fallback; };
