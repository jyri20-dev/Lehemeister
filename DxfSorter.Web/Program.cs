using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using DxfSorter.Web;
using DxfSorter.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
var http = new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) };
// NAS (api.php) võtab muutvaid päringuid vastu ainult selle päisega: teiselt saidilt saadetud vorm seda lisada ei saa.
http.DefaultRequestHeaders.Add("X-Lehemeister", "1");
builder.Services.AddScoped(_ => http);
var host = builder.Build();
// NAS-is küsitakse kõigepealt sisselogimist (Auth). Andmebaas (pingid, tabelid, kinnitused) laaditakse pärast sisselogimist
// enne esimest arvutust, et tulemus oleks sama mis Windowsi programmis (App.razor). Ilma NAS-ita (arendus) kohe.
await Auth.InitAsync(http);
// 1.31.0: andmebaasi haldab veebis ainult administraator, teistele seda ei laadita.
if (Auth.LoggedIn && (Auth.IsAdmin || !Auth.Required)) await UserData.InitAsync(http);
await host.RunAsync();
