using System;
using System.Collections.Generic;
using System.Reflection;

namespace Mgt2.Api
{
    public interface ICommandContext
    {
        void Request(string command);
        long AppliedBalance { get; set; }
        string? LocalCheckpoint { get; set; }
    }

    public abstract class Mod
    {
        public virtual void OnCommand(int company, string command) { }
        public abstract void OnLoad(IModContext context);
        public virtual void OnWorldReady(IGameApi game, bool loadedFromSave) { }
        public virtual void OnWeekCompleted(GameDate date) { }
        public virtual void OnTransaction(Transaction transaction) { }
        public virtual void OnRelease(Release release) { }
        public virtual void OnSharedStateChanged(string? json) { }
        public virtual void OnSaving(int slot) { }
        public virtual void OnSaved(int slot) { }
        public virtual void OnUnload() { }
    }

    public interface IModContext
    {
        string Id { get; }
        string DirectoryPath { get; }
        IGameApi Game { get; }
        string GetSetting(string key);
        string? GetSaveData();
        void SetSaveData(string? json);
        void Log(string message);
        void RegisterMenuAction(string id, string label, Action invoke);
        void Patch(MethodBase target, MethodInfo? prefix = null, MethodInfo? postfix = null);
    }

    public interface IGameApi
    {
        string Build { get; }
        int LanguageIndex { get; }
        bool IsMultiplayer { get; }
        bool IsHost { get; }
        bool IsWorldReady { get; }
        GameDate Date { get; }
        long Cash { get; }
        int PlayerCompanyId { get; }
        IReadOnlyList<GameEntity> GetEntities(EntityKind kind);
        IReadOnlyList<string> GetTopics();
        IReadOnlyList<string> GetGenres();
        string GetGameText(int index);
        void Notify(string message);
    }

    public enum EntityKind { Games, Companies, Employees, Platforms, Engines }

    public readonly struct GameEntity
    {
        public int Id { get; }
        public string Name { get; }
        public int OwnerId { get; }

        public GameEntity(int id, string name, int ownerId)
        {
            Id = id;
            Name = name;
            OwnerId = ownerId;
        }
    }

    public readonly struct GameDate
    {
        public int Year { get; }
        public int Month { get; }
        public int Week { get; }

        public GameDate(int year, int month, int week)
        {
            Year = year;
            Month = month;
            Week = week;
        }

        public override string ToString() => $"{Year:D4}-{Month:D2}/W{Week}";
    }

    public readonly struct Transaction
    {
        public long Amount { get; }
        public int Category { get; }
        public long Balance { get; }
        public bool IsIncome { get; }

        public Transaction(long amount, int category, long balance, bool isIncome)
        {
            Amount = amount;
            Category = category;
            Balance = balance;
            IsIncome = isIncome;
        }
    }

    public readonly struct Release
    {
        public int Id { get; }
        public string Name { get; }
        public int DeveloperId { get; }
        public int PublisherId { get; }
        public int Review { get; }

        public Release(int id, string name, int developerId, int publisherId, int review)
        {
            Id = id;
            Name = name;
            DeveloperId = developerId;
            PublisherId = publisherId;
            Review = review;
        }
    }
}
