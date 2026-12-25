using Tidemark.Api.Data;
using Tidemark.Api.Middleware;
using Tidemark.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpClient();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<OpenAiService>();
builder.Services.AddScoped<ChatGptImportService>();
builder.Services.AddDbContext<TidemarkDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Tidemark")));

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .WithOrigins("http://localhost:56100")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

// With no key the API would be open to anyone who can reach the port, so it does not start.
if (string.IsNullOrWhiteSpace(builder.Configuration["Tidemark:AccessKey"]))
    throw new InvalidOperationException("Set Tidemark__AccessKey (TIDEMARK_ACCESS_KEY with Docker) before starting.");

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseMiddleware<AccessKeyMiddleware>();
app.MapControllers();

await DatabaseBootstrapper.InitialiseAsync(app.Services);

app.Run();

public partial class Program;
