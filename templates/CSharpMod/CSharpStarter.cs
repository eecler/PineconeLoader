using Mgt2.Api;

namespace YourName;

public sealed class CSharpStarter : Mod
{
    public override void OnLoad(IModContext context)
    {
        context.Log("C# Starter loaded.");
        context.RegisterMenuAction("write-game-info", "Write game info to log", () =>
            context.Log($"Game build: {context.Game.Build}. Language index: {context.Game.LanguageIndex}."));
    }
}
