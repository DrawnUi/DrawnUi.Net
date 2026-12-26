using DrawnUi;
using PartsStudio;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder=WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
await Super.UseDrawnUi(builder).WithBaseUrl(builder.HostEnvironment.BaseAddress).BuildAndRunAsync();