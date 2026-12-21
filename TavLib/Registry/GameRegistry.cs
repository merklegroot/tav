using Microsoft.Extensions.DependencyInjection;
using Tav;
using Tav.Models;
using Tav.Store;

namespace Tav.Registry;

public static class GameRegistry
{
    public static IServiceCollection RegisterGame(this IServiceCollection collection)
    {
        return collection
            .AddSingleton<ITerminal, Terminal>()
            .AddSingleton<IRoomStore, RoomStore>()
            .AddSingleton<IMonsterStore, MonsterStore>()
            .AddSingleton<IManipulativeStore, ManipulativeStore>()
            .AddSingleton<IManipulativeUtil, ManipulativeUtil>()
            .AddSingleton<IMonsterImageStore, MonsterImageStore>()
            .AddSingleton<IManipulativeImageStore, ManipulativeImageStore>()
            .AddSingleton<IGameSave, GameSave>()
            .AddSingleton<GameState>(sp => GameSave.CreateFresh(
                sp.GetRequiredService<IRoomStore>(),
                sp.GetRequiredService<IManipulativeStore>()))
            .AddScoped<IApp, App>();
    }
}