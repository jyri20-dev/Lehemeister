using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using DxfSorter.Web;
using DxfSorter.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
var http = new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) };
builder.Services.AddScoped(_ => http);
var host = builder.Build();
// Andmebaas (pingid, tabelid, kinnitused) laaditakse NAS-ist enne esimest arvutust, et tulemus oleks sama mis Windowsi programmis.
await UserData.InitAsync(http);
await host.RunAsync();
