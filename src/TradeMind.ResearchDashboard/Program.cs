using TradeMind.ResearchDashboard;
using TradeMind.ResearchDashboard.Components;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5087");
builder.Services.AddRazorComponents();
builder.Services.AddSingleton(ResearchSnapshot.LoadDraft());

var app = builder.Build();
app.UseStaticFiles();
app.UseAntiforgery();
app.MapRazorComponents<App>();
app.Run();

public partial class Program { }
