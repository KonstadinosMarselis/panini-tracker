using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using PaniniTracker.Web;
using PaniniTracker.Web.Services;
using Blazor.DownloadFileFast;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped<ThemeService>();
builder.Services.AddScoped<CollectionViewPreference>();
builder.Services.AddScoped<CollectionEditQueue>();
builder.Services.AddScoped<MultiAlbumBackupService>();
builder.Services.AddScoped<AlbumCatalogService>();
builder.Services.AddScoped<BrowserStorageService>();
builder.Services.AddScoped<AlbumStorageService>();

await builder.Build().RunAsync();
