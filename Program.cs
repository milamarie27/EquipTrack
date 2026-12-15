using EquipTrack.Data;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

// Keeps SMART's item pictures in memory (up to ~100 MB) so each is downloaded once
builder.Services.AddMemoryCache(options => options.SizeLimit = 100 * 1024 * 1024);

// SMART's API (student accounts, item list, borrow requests). Address: appsettings.json -> Smart:BaseUrl
builder.Services.AddHttpClient<SmartApiClient>(http =>
{
    var baseUrl = builder.Configuration["Smart:BaseUrl"]!.TrimEnd('/') + "/";
    http.BaseAddress = new Uri(baseUrl);
    http.Timeout = TimeSpan.FromSeconds(15);
});

// Email -> SMART ID number links, so people can log in with email (App_Data/accounts.json)
builder.Services.AddSingleton<EmailDirectory>();

// Login cookie for students (accounts themselves are in SMART)
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/Login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// Home page = My Items (not logged in -> goes to Login)
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=MyItems}/{action=Index}/{id?}");

app.Run();
