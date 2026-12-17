using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Taye.WebAPI.Data;
using Taye.WebAPI.Services;

if (args is ["--create-family-password-hash"])
{
    FamilyPasswordPrompt.Run();
    return;
}

var builder = WebApplication.CreateBuilder(args);
var familyAccess = FamilyAccess.Read(builder.Configuration);
familyAccess.AddServices(builder.Services);

builder.Services.AddControllers().AddJsonOptions(options =>
    {
        // 配置 JSON 序列化
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.WriteIndented = true;
    });

builder.Services.AddOpenApi();

// 注册数据库上下文
builder.Services.AddDbContext<AppDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

    // 改为 PostgreSQL
    options.UseNpgsql(connectionString);

    // 开发环境显示 SQL 语句
    if (!familyAccess.Enabled && builder.Environment.IsDevelopment())
    {
        options.EnableSensitiveDataLogging();
        options.EnableDetailedErrors();
    }
});

// 添加这个配置：全局设置 DateTime 为 UTC
//AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

builder.Services.AddScoped<IFileUploadService, FileUploadService>();
builder.Services.AddScoped<ILevelConfigService, LevelConfigService>();
builder.Services.AddScoped<IReasonTemplateService, ReasonTemplateService>();
builder.Services.AddScoped<ITaskService, TaskService>();
builder.Services.AddScoped<IAchievementService, AchievementService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITimeZoneService, TimeZoneService>();

var app = builder.Build();

familyAccess.UseRequestPipeline(app);

if (!familyAccess.Enabled)
{
    if (app.Environment.IsDevelopment())
        app.MapOpenApi();
    app.MapScalarApiReference();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseAuthorization();
app.MapControllers();
app.MapFallbackToFile("index.html");

// Secure mode never applies schema changes on startup.
if (!familyAccess.Enabled && app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    dbContext.Database.Migrate();
}

app.Run();
