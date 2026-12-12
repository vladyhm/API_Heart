using Revanncha.Api.Development;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.MapDevelopmentEndpoints();

app.Run();
