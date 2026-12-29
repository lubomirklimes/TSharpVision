// Uses internal hooks of the SDL driver, builds only inside this repository and is no template for applications.
using TSharpVision.Samples.SDLHostedUI;

string? backend = Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND");

using (var host = new Host("SDL Hosted UI", backend: backend))
{
    Console.WriteLine($"{host.Backend}: F10 opens and hides the interface, F9 changes its layout, F11 ends its session.");
    host.Run();
    Console.WriteLine($"ticks {host.Simulation.Ticks} dropped {host.Simulation.Dropped} frames {host.Presented} without image {host.NoImage} sessions {host.Sessions}");
}
return 0;
