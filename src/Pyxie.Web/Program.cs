using Pyxie.Data.DependencyInjection;
using Pyxie.Data.Limits;
using Pyxie.Runtime.DependencyInjection;
using Pyxie.Web.Components;
using Pyxie.Web.Hosting;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// The Markdown editor sends the complete value in a JS interop message. A JSON-escaped UTF-16 code unit can take six bytes.
builder.Services.AddRazorComponents().AddInteractiveServerComponents()
	.AddHubOptions(options => options.MaximumReceiveMessageSize = (6 * PyxieLimits.MaxInstructionTemplateLength) + 8192);
builder.Services.AddPyxieDatabase(builder.Configuration);
builder.Services.AddPyxieData();
builder.Services.AddPyxieRuntime(builder.Configuration);
builder.Services.AddPyxieBlazorise(builder.Configuration);
PyxieMcpHosting.Register(builder.Services);

WebApplication app = builder.Build();

await app.OpenPyxieDatabasesAsync();
await app.OpenPyxieRepositoryAsync();

if (!app.Environment.IsDevelopment())
{
	app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UsePyxieRouting();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapPyxieRepositoryArchive();
app.MapPyxieSettingsExport();
app.MapPyxieMedia();
PyxieMcpHosting.Map(app);
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();
