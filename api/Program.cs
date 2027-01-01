using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<SupabaseTokenValidator>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.UseMiddleware<RequireSignInMiddleware>();

builder.Build().Run();
