using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Raylib_cs;
using TavRay;
using TavRay.Registry;

namespace Tav;

public static class Program
{
    public static void Main(string[] args)
    {
        // 66×22 Anonymous Pro cells plus the 16px margin. Wider than this leaves an empty strip on the right.
        const int screenWidth = 720;
        const int screenHeight = 450;

        Raylib.InitWindow(screenWidth, screenHeight, "Ashen Keep");
        Raylib.SetExitKey(KeyboardKey.KEY_NULL);
        Raylib.SetTargetFPS(60);
        Raylib.ShowCursor();
        Raylib.PollInputEvents();
        RayMonoFont.Load();
        try
        {
            HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
            builder.Services.RegisterRay();

            using IHost host = builder.Build();
            using IServiceScope scope = host.Services.CreateScope();
            IApp app = scope.ServiceProvider.GetRequiredService<IApp>();
            var rayConsole = scope.ServiceProvider.GetRequiredService<RayConsoleWrapper>();

            Task appTask = Task.Run(() => app.Run());

            while (!appTask.IsCompleted)
            {
                if (Raylib.WindowShouldClose())
                {
                    Raylib.CloseWindow();
                    Environment.Exit(0);
                }

                rayConsole.View.Update();
                Raylib.BeginDrawing();
                Raylib.ClearBackground(AnsiConsoleRenderer.Background);
                int w = Raylib.GetScreenWidth();
                int h = Raylib.GetScreenHeight();
                var content = new Rectangle(16, 16, Math.Max(1, w - 32), Math.Max(1, h - 32));
                rayConsole.DrawPresentedFrame(content);
                Raylib.EndDrawing();

                rayConsole.CollectInputAfterPresent();
            }

            appTask.GetAwaiter().GetResult();

            if (IsSnapshotMode())
                Console.Write(rayConsole.GetPresentedText());
        }
        finally
        {
            RayMonoFont.Unload();
            Raylib.CloseWindow();
        }
    }

    private static bool IsSnapshotMode() =>
        string.Equals(Environment.GetEnvironmentVariable("TAV_SNAPSHOT"), "1", StringComparison.Ordinal);
}
