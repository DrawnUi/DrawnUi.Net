using DrawnUi.Infrastructure;
using Hello;
using HelloBlazor;

// The same accessibility roles as the web app (HelloBlazor Program.cs): the pages' text comes from them.
SkiaLabel.DefaultAccessibilityRole = Aria.RoleText;
SkiaButton.DefaultAccessibilityRole = Aria.RoleButton;

if (!ShellPrerender.RunIfRequested(HelloHead.Title, HelloApp.BuildContent))
    Console.WriteLine("Set DRAWNUI_PRERENDER=<published wwwroot> (and DRAWNUI_SITE_URL=<site address>).");
