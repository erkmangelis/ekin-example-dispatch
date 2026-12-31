var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();
builder.AddObservability();
builder.AddDatabase();
builder.AddCaching();
builder.AddJobs();
builder.AddOidcAuth();
builder.Services.AddApiKeys();
builder.Services.AddScoped<AppEvents>();
builder.AddWebhooks();
builder.AddNotifications();
builder.Services.AddMembers();
builder.Services.AddParcels();
builder.Services.AddFleetJobs();
builder.AddSearch();
builder.AddGrpcApi();
builder.AddMessaging();
builder.AddDemo();

var app = builder.Build();

// Before anything that opens a connection: on an empty SQL Server the migration creates the
// database, and a connection tried before that (a job store's, for one) fails the start.
await app.PrepareDatabaseAsync();

app.UseApiDefaults();
app.MapHealthEndpoints();
app.MapDemoIssuer();

var api = app.NewVersionedApi();
var v1 = api.MapVersionedGroup(ApiVersions.V1);
v1.MapMemberEndpoints();
v1.MapShopEndpoints();
v1.MapDispatchEndpoints();
v1.MapDriverEndpoints();
v1.MapTrackingEndpoints();
v1.MapWebhookEndpoints();
v1.MapNotificationEndpoints();
v1.MapApiKeyEndpoints();
v1.MapProfileEndpoints();
v1.MapDemoEndpoints(app.Configuration);

var admin = v1.MapGroup("/admin").WithTags("Admin");
admin.MapCompanyAdminEndpoints();
admin.MapAuditAdminEndpoints();
admin.MapJobAdminEndpoints();
admin.MapNotificationAdminEndpoints();
admin.MapSearchAdminEndpoints();

app.MapGrpcApi();

app.MapJobsDashboard();

// Last: index.html for every other path that is not the API's (docs/web.md).
app.MapWebAppFallback();

await app.RunAsync();
