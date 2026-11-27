using CinemaFind.Data;
using CinemaFind.Models;
using CinemaFind.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection") 
     ?? throw new InvalidOperationException(
         "Connection string 'DefaultConnection' not found.");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();


builder.Services
    .AddDefaultIdentity<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 8;
        options.Password.RequiredUniqueChars = 1;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;

        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(15);

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;

        options.SignIn.RequireConfirmedAccount = false;
        options.SignIn.RequireConfirmedEmail = false;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>();


// NEW: in-memory cache + the recommendation service (DBSCAN + Apriori + ID3).
builder.Services.AddMemoryCache();
builder.Services.AddScoped<IRecommendationService, RecommendationService>();
builder.Services.AddScoped<PosterImporter>();

builder.Services.AddControllersWithViews();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();

    var context = scope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();

    // NEW: make sure the schema is up to date, then add the sample data.
    await context.Database.MigrateAsync();
    await DbSeeder.SeedAsync(context);

    // NEW: download posters for films that do not have one yet (background, needs internet).
    _ = Task.Run(async () =>
    {
        try
        {
            using var importScope = app.Services.CreateScope();

            var importer = importScope.ServiceProvider
                .GetRequiredService<PosterImporter>();

            await importer.ImportMissingAsync(app.Lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            // application is shutting down
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Poster import failed.");
        }
    });
}


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();

app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapRazorPages();

app.Run();
