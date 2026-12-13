using System;
using System.Globalization;
using System.Reflection;
using Mgt2.Api;

namespace Mgt2.Samples;

public sealed class DevelopmentQuality : Mod
{
    private static float multiplier = 1f;
    private IModContext context = null!;

    public override void OnLoad(IModContext context)
    {
        this.context = context;
        var target = typeof(taskGame).GetMethod(nameof(taskGame.Work), new[] { typeof(float), typeof(int) })
            ?? throw new MissingMethodException(nameof(taskGame), nameof(taskGame.Work));
        var prefix = typeof(DevelopmentQuality).GetMethod(nameof(ScaleQuality), BindingFlags.Static | BindingFlags.NonPublic)!;
        context.Patch(target, prefix: prefix);
    }

    public override void OnWorldReady(IGameApi game, bool loadedFromSave)
    {
        double requested = double.Parse(context.GetSetting("multiplier"), CultureInfo.InvariantCulture);
        multiplier = (float)Math.Clamp(requested, .25, 3.0);
        context.Log("Development quality multiplier: " + multiplier.ToString(CultureInfo.InvariantCulture) + ".");
    }

    public override void OnUnload() => multiplier = 1f;

    private static void ScaleQuality(taskGame __instance, ref float __0, int __1)
    {
        if (multiplier == 1f || __1 < 0 || __1 > 3 || __0 <= 0f)
            return;

        var work = __instance.gS_;
        if (!work || !work.inDevelopment || work.devPoints <= 0f || work.typ_contractGame)
            return;

        var studio = work.mS_;
        if (!studio || studio.multiplayer || studio.myID < 100000 || work.ownerID != studio.myID ||
            work.developerID != studio.myID)
            return;

        __0 *= multiplier;
    }
}
