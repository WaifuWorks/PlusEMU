using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Plugin.Protocol;
using Plus.PluginHost;
using Plus.Plugins;
using Plus.Plugins.Storage;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugins folder on disk, a fake hotel, and a plugin manager that runs real plugin processes.</summary>
internal sealed class PluginHarness : IAsyncDisposable
{
    public static readonly PlayerSnapshot Frank = new(42, "Frank", "hr-100-61", "M", "hello", 15);

    public PluginHarness(Action<PluginOptions>? configure = null, IPluginProcessLauncher? launcher = null)
    {
        Root = Directory.CreateTempSubdirectory("plus-plugins-").FullName;
        Options = new() { Directory = Root, StartSeconds = 20, StopSeconds = 5, FirstRestartDelayMs = 50, LongestRestartDelayMs = 400 };
        configure?.Invoke(Options);
        Launcher = launcher ?? RealLauncher();
        Manager = NewManager();
    }

    public string Root { get; }
    public PluginOptions Options { get; }
    public FakeHotel Hotel { get; } = new();
    public IPluginProcessLauncher Launcher { get; }
    public PluginManager Manager { get; private set; }

    public static PluginProcessLauncher RealLauncher() =>
        new(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Plus Emulator.exe" : "Plus Emulator"), [PluginHostProgram.Switch]);

    public static string TestPlugin(string id) => Path.Combine(AppContext.BaseDirectory, "testplugins", id + ".dll");

    public string DataDirectory(string id) => Directory.CreateDirectory(Path.Combine(Root, ".data", id)).FullName;

    public PluginHarness Add(string id, string? startMode = null)
    {
        File.Copy(TestPlugin(id), Path.Combine(Root, id + ".dll"), overwrite: true);

        if (startMode != null) {
            File.WriteAllText(Path.Combine(DataDirectory(id), "mode.txt"), startMode);
        }

        return this;
    }

    public PluginManager NewManager() => Manager = new(Options, Launcher, Hotel, NullLogger.Instance, TimeProvider.System);

    public async Task<PluginHarness> Started()
    {
        await Manager.StartAsync();

        // A plugin gets the list of players when it becomes active. A test that sends a login right away must come after that list,
        // because this fake hotel does not put the login and the list in one order as the real hotel does.
        await Until(() => Manager.List().All(plugin => plugin.State != PluginState.Active || plugin.EventsWaiting == 0), "every active plugin has its list of players");

        return this;
    }

    public async Task<PluginStatus> WaitFor(string id, PluginState state, int seconds = 30, Func<PluginStatus, bool>? and = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        PluginStatus? last = null;

        while (DateTime.UtcNow < deadline) {
            last = Manager.Find(id);

            if (last?.State == state && (and == null || and(last))) {
                return last;
            }

            await Task.Delay(20);
        }

        Assert.Fail($"'{id}' did not reach {state} in {seconds} s. Last: {last?.State.ToString() ?? "not listed"} {last?.Detail}");

        return last!;
    }

    public PluginStatus Status(string id) => Manager.Find(id) ?? throw new InvalidOperationException($"'{id}' is not listed.");

    public void Run(string plugin, string command, params string[] arguments) =>
        Assert.True(Manager.ExecuteCommand(plugin, command, Frank, arguments), $"'{plugin}' did not take the command '{command}'.");

    public string RunAndRead(string plugin, string command, params string[] arguments)
    {
        Run(plugin, command, arguments);

        return Hotel.NextWhisper().Text;
    }

    /// <summary>Waits until something is true that another thread or process brings about.</summary>
    public static async Task Until(Func<bool> done, string what, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);

        while (!done()) {
            Assert.True(DateTime.UtcNow < deadline, $"This did not happen in {seconds} s: {what}");
            await Task.Delay(10);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Manager.DisposeAsync();

        try {
            Directory.Delete(Root, recursive: true);
        }
        // Windows can keep an unloaded plugin DLL locked for a moment; a leftover temp folder is harmless.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
        }
    }
}

internal sealed partial class FakeHotel : IPluginEnvironment
{
    public ConcurrentDictionary<string, (string Plugin, PluginCommand Command)> Commands { get; } = new();
    public ConcurrentDictionary<string, string> Settings { get; } = new();
    public ConcurrentDictionary<string, string> Texts { get; } = new();
    public HashSet<string> CoreCommands { get; } = [];
    public BlockingCollection<(int PlayerId, string Text)> Whispers { get; } = new();
    public BlockingCollection<(int PlayerId, string Text)> Alerts { get; } = new();
    public ConcurrentQueue<(string Plugin, PluginLogLevel Level, string Message)> Logs { get; } = new();
    public MemoryPluginStorage Store { get; } = new();

    /// <summary>False for a hotel that gives plugins no storage.</summary>
    public bool HasStorage { get; set; } = true;

    /// <summary>A storage on a real database, for the tests that have one. Otherwise the tables are kept in memory.</summary>
    public IPluginStorage? Database { get; set; }

    public IPluginStorage? Storage => HasStorage ? Database ?? Store : null;

    /// <summary>What players own in this hotel, by player and currency number. A player who is not here does not exist.</summary>
    public ConcurrentDictionary<(int Player, int Type), int> Wallets { get; } = new();
    public ConcurrentDictionary<(int Player, string Badge), bool> Badges { get; } = new();
    public ConcurrentDictionary<int, PlayerProfileRow> Profiles { get; } = new();
    public ConcurrentQueue<(string Plugin, string Text)> Audits { get; } = new();

    /// <summary>While set, a change of currency waits for it, as a slow hotel would.</summary>
    public volatile TaskCompletionSource? HoldCurrency;
    public int CurrencyCalls;

    public async Task<CallOutcome> ChangeCurrencyAsync(int playerId, int type, int amount)
    {
        Interlocked.Increment(ref CurrencyCalls);

        if (HoldCurrency is { } hold) {
            await hold.Task;
        }

        return ChangeCurrency(playerId, type, amount);
    }

    private CallOutcome ChangeCurrency(int playerId, int type, int amount)
    {
        if (!Wallets.TryGetValue((playerId, type), out var balance)) {
            return CallStatus.NotFound;
        }

        if (balance + amount < 0) {
            return new CallOutcome(CallStatus.Invalid, "The player does not have enough of this currency.");
        }

        Wallets[(playerId, type)] = balance + amount;

        return CallStatus.Ok;
    }

    public Task<CallOutcome> ChangeBadgeAsync(int playerId, string badge, bool take)
    {
        if (take) {
            return Task.FromResult<CallOutcome>(Badges.TryRemove((playerId, badge), out _) ? CallStatus.Ok : CallStatus.NotFound);
        }

        Badges[(playerId, badge)] = true;

        return Task.FromResult<CallOutcome>(CallStatus.Ok);
    }

    public Task<IReadOnlyList<PlayerProfileRow>> ProfilesAsync(IReadOnlyList<int> ids, string name) =>
        Task.FromResult<IReadOnlyList<PlayerProfileRow>>(Profiles.Values.Where(profile => ids.Contains(profile.Player.Id) || name.Length > 0 && profile.Player.Name == name).ToList());

    public void Audit(string pluginId, string text) => Audits.Enqueue((pluginId, text));

    /// <summary>The furni that players have in the inventory, by player and definition.</summary>
    public ConcurrentDictionary<(int Player, int Definition), int> Inventory { get; } = new();

    /// <summary>What the actions of plugins did, one line each, in order.</summary>
    public ConcurrentQueue<string> Done { get; } = new();

    /// <summary>A furni that this hotel never gives.</summary>
    public const int Ungivable = 666;

    private bool Exists(int playerId) => Wallets.Keys.Any(key => key.Player == playerId);

    private Task<CallOutcome> Act(int playerId, string line, CallOutcome? refused = null)
    {
        if (!Exists(playerId)) {
            return Task.FromResult<CallOutcome>(CallStatus.NotFound);
        }

        if (refused is { } outcome) {
            return Task.FromResult(outcome);
        }

        Done.Enqueue(line);

        return Task.FromResult<CallOutcome>(CallStatus.Ok);
    }

    public Task<CallOutcome> GiveFurniAsync(int playerId, int definitionId, int amount)
    {
        var outcome = Act(playerId, $"furni {playerId} {definitionId} x{amount}", definitionId == Ungivable ? new CallOutcome(CallStatus.Invalid, "The hotel does not give this furni.") : null);

        if (outcome.Result.Status == CallStatus.Ok) {
            Inventory.AddOrUpdate((playerId, definitionId), amount, (_, held) => held + amount);
        }

        return outcome;
    }

    public Task<CallOutcome> SetLookAsync(int playerId, string look, string gender) =>
        Act(playerId, $"look {playerId} {look} {gender}", look.Contains("nope") ? new CallOutcome(CallStatus.Invalid, "refused") : null);

    public Task<CallOutcome> SetMottoAsync(int playerId, string motto) => Act(playerId, $"motto {playerId} {motto}");

    public Task<CallOutcome> GiveEffectAsync(int playerId, int effectId, int seconds) => Act(playerId, $"effect {playerId} {effectId} {seconds}s");

    public Task<CallOutcome> ShowEffectAsync(int playerId, int effectId) => Act(playerId, $"show {playerId} {effectId}");

    public Task<CallOutcome> KickAsync(int playerId, string reason) => Act(playerId, $"kick {playerId} {reason}".TrimEnd());

    public Task<CallOutcome> MuteAsync(int playerId, int seconds) => Act(playerId, $"mute {playerId} {seconds}s");

    public Task<CallOutcome> BanAsync(string pluginId, int playerId, long seconds, string reason) => Act(playerId, $"ban {playerId} {seconds}s by {pluginId}: {reason}");

    public CallStatus Bubble(int playerId, string text, string image) => Act(playerId, $"bubble {playerId} {text} {image}".TrimEnd()).Result.Status;

    public Task<(CallOutcome Outcome, int Count)> CountFurniAsync(int playerId, int definitionId) =>
        Task.FromResult<(CallOutcome, int)>(Exists(playerId) ? (CallStatus.Ok, Inventory.GetValueOrDefault((playerId, definitionId))) : (CallStatus.NotFound, 0));

    /// <summary>The players among <see cref="Online"/> whose avatar is idle.</summary>
    public HashSet<int> Idle { get; } = [];

    /// <summary>The keys that each plugin made known to the hotel.</summary>
    public ConcurrentDictionary<string, (string Key, string Description)[]> RegisteredKeys { get; } = new();

    /// <summary>The keys and numbers that a player has in this hotel.</summary>
    public ConcurrentDictionary<int, (string[] Keys, Dictionary<string, int> Numbers)> Rights { get; } = new();

    public event Action<int>? RightsChanged;

    /// <summary>True for a hotel that cannot store the keys of a plugin, as with a database error.</summary>
    public bool FailRegisterKeys { get; set; }

    public void RegisterKeys(string pluginId, IReadOnlyList<(string Key, string Description)> keys)
    {
        if (FailRegisterKeys) {
            throw new InvalidOperationException("The keys could not be stored, on purpose.");
        }

        RegisteredKeys[pluginId] = keys.ToArray();
    }

    public PlayerRightsRow RightsOf(int playerId, IReadOnlyList<string> keys, IReadOnlyList<string> numberKeys) =>
        Rights.TryGetValue(playerId, out var rights)
            ? new(playerId, keys.Where(rights.Keys.Contains).ToArray(), numberKeys.Where(rights.Numbers.ContainsKey).Select(key => new RightNumber(key, rights.Numbers[key])).ToArray())
            : new(playerId, [], []);

    /// <summary>Gives a player new rights, as a change of rank does.</summary>
    public void SetRights(int playerId, string[] keys, Dictionary<string, int>? numbers = null)
    {
        Rights[playerId] = (keys, numbers ?? []);
        RightsChanged?.Invoke(playerId);
    }

    /// <summary>The players who are online when a plugin process starts.</summary>
    public List<PlayerSnapshot> Online { get; } = [];

    /// <summary>Players who come online right after the first full list was read: a login while a plugin loads.</summary>
    public List<PlayerSnapshot> JoinAfterFirstList { get; } = [];
    private int _lists;

    public void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use)
    {
        lock (Online) {
            use(Online.ToArray());

            if (++_lists == 1) {
                Online.AddRange(JoinAfterFirstList);
            }
        }
    }

    public void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>, IReadOnlyList<int>> use)
    {
        lock (Online) {
            use(Online.ToArray(), Idle.ToArray());
        }
    }

    public (int PlayerId, string Text) NextWhisper(int seconds = 30) =>
        Whispers.TryTake(out var whisper, TimeSpan.FromSeconds(seconds)) ? whisper : throw new TimeoutException($"No whisper arrived in {seconds} s.");

    public bool TryAddCommand(string pluginId, PluginCommand command, out string error)
    {
        error = "";

        if (CoreCommands.Contains(command.Name) || !Commands.TryAdd(command.Name, (pluginId, command))) {
            error = $"The command '{command.Name}' is already taken.";

            return Commands.TryGetValue(command.Name, out var existing) && existing.Plugin == pluginId && !CoreCommands.Contains(command.Name);
        }

        return true;
    }

    public void RemoveCommand(string pluginId, string name)
    {
        if (Commands.TryGetValue(name, out var existing) && existing.Plugin == pluginId) {
            Commands.TryRemove(name, out _);
        }
    }

    public string EnsureSetting(string key, string defaultValue) => Settings.GetOrAdd(key, defaultValue);

    public string EnsureText(string key, string defaultValue) => Texts.GetOrAdd(key, defaultValue);

    public CallStatus Whisper(int playerId, string text)
    {
        Whispers.Add((playerId, text));

        return CallStatus.Ok;
    }

    public CallStatus Alert(int playerId, string text)
    {
        Alerts.Add((playerId, text));

        return CallStatus.Ok;
    }

    public void Log(string pluginId, PluginLogLevel level, string message) => Logs.Enqueue((pluginId, level, message));

    /// <summary>The named messages that went to the clients of players, with the body as text.</summary>
    public ConcurrentQueue<(int PlayerId, string Name, int Request, string Body)> ClientSends { get; } = new();

    public bool SendToClient(int playerId, string name, int request, ReadOnlyMemory<byte> body)
    {
        ClientSends.Enqueue((playerId, name, request, Encoding.UTF8.GetString(body.Span)));

        return true;
    }

    /// <summary>The kept Wired boxes of plugins, in memory. Null for a hotel that takes no Wired boxes from plugins.</summary>
    public PluginRegistrations? Registrations { get; set; } = new(new MemoryPluginRegistrationStore());

    /// <summary>The names of plugin boxes that were new, in the order in which they came.</summary>
    public ConcurrentQueue<string> WiredAdded { get; } = new();

    public void WiredBoxesAdded(IReadOnlyCollection<string> names)
    {
        foreach (var name in names) {
            WiredAdded.Enqueue(name);
        }
    }

    /// <summary>The plugin triggers that plugins fired with a call: room, name, avatar, furni and key.</summary>
    public ConcurrentQueue<(int RoomId, string Name, int Avatar, int Furni, int Key)> FiredTriggers { get; } = new();

    /// <summary>The rooms that are loaded in this hotel. A trigger fired in another room is not found.</summary>
    public HashSet<int> LoadedRooms { get; } = [15];

    public CallStatus FireWiredTrigger(int roomId, string name, int avatar, int furni, int key)
    {
        if (!LoadedRooms.Contains(roomId)) {
            return CallStatus.NotFound;
        }

        FiredTriggers.Enqueue((roomId, name, avatar, furni, key));

        return CallStatus.Ok;
    }

    /// <summary>The item names of furni that this hotel has of its own.</summary>
    public HashSet<string> HotelFurni { get; } = ["furnisher_slow"];

    /// <summary>The furniture rows that plugins added, by item name.</summary>
    public ConcurrentDictionary<string, (string Plugin, FurniRowSpec Row)> FurniRows { get; } = new();

    /// <summary>The names of plugin interactions and balls that were new, in the order in which they came.</summary>
    public ConcurrentQueue<string> FurniNamesAdded { get; } = new();

    public void FurniAdded(IReadOnlyCollection<string> names)
    {
        foreach (var name in names) {
            FurniNamesAdded.Enqueue(name);
        }
    }

    public RegistrationOutcome AddFurniRow(string pluginId, FurniRowSpec row)
    {
        lock (HotelFurni) {
            return HotelFurni.Contains(row.ItemName) || !FurniRows.TryAdd(row.ItemName, (pluginId, row)) ? new(true, "", "exists") : new(true, "", "added");
        }
    }
}

/// <summary>The rows of plugin registrations, in memory.</summary>
internal sealed class MemoryPluginRegistrationStore : IPluginRegistrationStore
{
    private readonly Dictionary<string, PluginRegistrationRow> _rows = new(StringComparer.Ordinal);

    public IReadOnlyList<PluginRegistrationRow> Load()
    {
        lock (_rows) {
            return _rows.Values.ToList();
        }
    }

    public void Save(PluginRegistrationRow row)
    {
        lock (_rows) {
            _rows[row.Name] = row;
        }
    }

    public int Forget(string pluginId)
    {
        lock (_rows) {
            var gone = _rows.Values.Where(row => row.PluginId == pluginId).Select(row => row.Name).ToList();

            foreach (var name in gone) {
                _rows.Remove(name);
            }

            return gone.Count;
        }
    }
}
