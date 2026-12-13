using System;
using System.Globalization;
using Mgt2.Api;

namespace Mgt2.Samples;

public sealed class WeeklyMilestones : Mod
{
    private IModContext context = null!;
    private long trackedWeeks;
    private int interval;

    public override void OnLoad(IModContext context)
    {
        this.context = context;
        context.RegisterMenuAction("write-status", "Write milestone status to log", WriteStatus);
    }

    public override void OnWorldReady(IGameApi game, bool loadedFromSave)
    {
        interval = Math.Clamp(int.Parse(context.GetSetting("interval"), CultureInfo.InvariantCulture), 1, 52);
        trackedWeeks = 0;
        if (loadedFromSave && context.GetSaveData() is string state)
        {
            if (long.TryParse(state, NumberStyles.None, CultureInfo.InvariantCulture, out long count))
                trackedWeeks = count;
            else
                context.Log("Unrecognized milestone state. Starting the counter at zero.");
        }

        context.Log($"Milestones ready: loadedFromSave={loadedFromSave}, trackedWeeks={trackedWeeks}, interval={interval}.");
    }

    public override void OnWeekCompleted(GameDate date)
    {
        if (trackedWeeks == long.MaxValue)
            return;
        trackedWeeks++;
        if (trackedWeeks % interval != 0)
            return;

        string news = context.Game.LanguageIndex == 9
            ? $"Веха студии: недель с начала отсчёта — {trackedWeeks}."
            : $"Studio milestone: {trackedWeeks} tracked weeks.";
        context.Game.Notify(news);
        context.Log($"{news} Game date: {date}.");
    }

    public override void OnSaving(int slot)
        => context.SetSaveData(trackedWeeks.ToString(CultureInfo.InvariantCulture));

    public override void OnSaved(int slot)
        => context.Log($"Saved milestone counter: slot={slot}, trackedWeeks={trackedWeeks}.");

    private void WriteStatus()
    {
        if (context.Game.IsWorldReady)
            context.Log($"Tracked weeks in current studio: {trackedWeeks}.");
        else
            context.Log("Weekly Milestones is ready. Start or load a single-player game to track weeks.");
    }
}
