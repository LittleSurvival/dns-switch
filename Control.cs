using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace DnsSwitch;

public record Owned(Target Target, Server[] Original, Server[] Applied, Server[]? Previous = null);
public record State(Profile Profile, Owned[] Owned, bool Pending = false);
public record Change(Target Target, Server[] Before, Server[] After);
public record Transition(State Pending, State Final, Change[] Changes, bool External);
public static class Control
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DnsSwitch");
    static readonly string PathName = Path.Combine(Folder, "settings.json");
    public static State Load() => File.Exists(PathName)
        ? JsonSerializer.Deserialize<State>(File.ReadAllText(PathName)) ?? throw new InvalidDataException("設定檔無法讀取。")
        : new(Profile.Default(), []);
    public static void Save(State state)
    {
        Directory.CreateDirectory(Folder);
        var temp = PathName + ".new";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        { JsonSerializer.Serialize(file, state); file.Flush(true); }
        File.Move(temp, PathName, true);
    }
    public static Transition Plan(State current, Profile profile, bool on, Func<Target, Server[]> read)
    {
        var wanted = on ? profile.Desired() : new Dictionary<Target, Server[]>();
        var pending = new List<Owned>();
        var final = new List<Owned>();
        var changes = new List<Change>();
        bool external = false;
        foreach (var target in current.Owned.Select(x => x.Target).Union(wanted.Keys))
        {
            var before = read(target);
            var owned = current.Owned.SingleOrDefault(x => x.Target == target);
            var original = owned?.Original ?? before;
            bool matches = owned == null || before.SequenceEqual(owned.Applied) ||
                before.SequenceEqual(original) || (owned.Previous != null && before.SequenceEqual(owned.Previous));
            if (!matches)
            {
                if (on) throw new InvalidOperationException("Windows 的 DNS 已變更。請先關閉 DNS 控制，再重新套用。");
                external = true;
                continue;
            }
            bool keep = wanted.TryGetValue(target, out var next);
            next ??= original;
            pending.Add(new(target, original, next, before));
            if (keep) final.Add(new(target, original, next));
            if (!before.SequenceEqual(next)) changes.Add(new(target, before, next));
        }
        return new(new(current.Profile, pending.ToArray(), true), new(profile, final.ToArray()), changes.ToArray(), external);
    }

    public static async Task<bool> Apply(State current, Profile profile, bool on)
    {
        var plan = Plan(current, profile, on, WindowsDns.Read);
        if (plan.Changes.Length > 0)
        {
            var payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(plan.Changes));
            if (payload.Length > 30000) throw new InvalidOperationException("介面設定超過 Windows 命令列容量。");
            Save(plan.Pending);
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            info.ArgumentList.Add("--apply"); info.ArgumentList.Add(payload);
            Process helper;
            try { helper = Process.Start(info) ?? throw new IOException("無法開啟 DNS 設定程序。"); }
            catch { Save(current); throw; }
            using (helper)
            {
                await helper.WaitForExitAsync();
                if (helper.ExitCode != 0)
                {
                    if (helper.ExitCode == Worker.Incomplete || helper.ExitCode < 0)
                        throw new InvalidOperationException("DNS 套用中斷。請點選「還原設定」完成復原。");
                    Save(current);
                    if (helper.ExitCode == Worker.Conflict) throw new InvalidOperationException("介面設定已變更，請重新開啟面板再試。");
                    throw new Win32Exception(helper.ExitCode);
                }
            }
        }
        Save(plan.Final);
        return plan.External;
    }
}
public static class Worker
{
    public const int Conflict = 12001, Incomplete = 12002;
    public static int Execute(Change[] changes, Func<Target, Server[]> read, Action<Target, Server[]> write)
    {
        var attempted = new List<Change>();
        try
        {
            foreach (var change in changes)
            {
                if (!read(change.Target).SequenceEqual(change.Before)) throw new Win32Exception(Conflict);
                attempted.Add(change);
                write(change.Target, change.After);
                if (!read(change.Target).SequenceEqual(change.After)) throw new Win32Exception(13);
            }
            return 0;
        }
        catch (Exception ex)
        {
            bool complete = true;
            foreach (var change in attempted.AsEnumerable().Reverse())
            {
                try
                {
                    var actual = read(change.Target);
                    if (actual.SequenceEqual(change.Before)) continue;
                    write(change.Target, change.Before);
                    complete &= read(change.Target).SequenceEqual(change.Before);
                }
                catch { complete = false; }
            }
            return complete ? (ex is Win32Exception w ? w.NativeErrorCode : 13) : Incomplete;
        }
    }
    public static int Run(string payload)
    {
        try
        {
            using var mutex = new Mutex(false, @"Global\DnsSwitch.Change.908C8AD7");
            try { if (!mutex.WaitOne(0)) return 170; } catch (AbandonedMutexException) { }
            try
            {
                var changes = JsonSerializer.Deserialize<Change[]>(Convert.FromBase64String(payload))!;
                if (changes.Length > 4) return 87;
                foreach (var change in changes)
                {
                    foreach (var s in change.Before.Concat(change.After))
                    {
                        var ip = System.Net.IPAddress.Parse(s.Address);
                        if ((ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) != change.Target.V6 ||
                            s.Address != ip.ToString() || (s.Template != null && (!Uri.TryCreate(s.Template, UriKind.Absolute, out var uri) || uri.Scheme != "https")))
                            return 87;
                    }
                }
                return Execute(changes, WindowsDns.Read, WindowsDns.Write);
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch { return 87; }
    }
}
public static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Enabled
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue("DNS Switch") is string; }
    }
    public static void Set(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (enable) key.SetValue("DNS Switch", "\"" + Environment.ProcessPath + "\" --background");
        else key.DeleteValue("DNS Switch", false);
    }
    public static void RemoveIfCurrentExecutable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (string.Equals(key?.GetValue("DNS Switch") as string, "\"" + Environment.ProcessPath + "\" --background", StringComparison.OrdinalIgnoreCase))
            key!.DeleteValue("DNS Switch", false);
    }
}
