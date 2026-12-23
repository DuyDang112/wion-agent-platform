using WionAgent.ControlPlane.Host.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.AddControlPlane();

var app = builder.Build();
app.UseControlPlanePipeline();
app.MapControlPlaneEndpoints();
app.Run();
