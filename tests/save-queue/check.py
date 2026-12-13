"""Run isolated SaveGame rollback cases against the production patch on .NET 10.

Run: python tests/save-queue/check.py. Set DOTNET to a non-default dotnet host.
PlayerStore and logging are fixtures; this does not run Unity or touch a save.
"""
from pathlib import Path
import os
import subprocess
import tempfile

repo = Path(__file__).resolve().parents[2]


def take(file, declaration):
    text = (repo / "src" / file).read_text(encoding="utf-8-sig")
    start = text.index(declaration)
    brace = text.index("{", start)
    depth, end = 1, brace + 1
    while depth:
        depth += (text[end] == "{") - (text[end] == "}")
        end += 1
    return text[start:end]


support = """
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
namespace DeepSpaceArcade {
class StorePhoneClient { }
static class RNG { public static int GetRandomInt(int min, int max) => min; }
class PlayerStore {
    public Dictionary<long, StorePhoneClient> PhoneClientDict = new Dictionary<long, StorePhoneClient>();
    public Dictionary<string, string> itemDisplayNameCache = new Dictionary<string, string>();
    public List<string> futurStoreClientIdQueue = new List<string>();
    public List<int> futurStoreClientDayQueue = new List<int>();
}
static class ArcMarket { internal const string StateKey = "__arcade_market__"; }
static class ArcLog {
    internal static void Warn(string _) {}
    internal static void Error(string _, Exception e) { throw new Exception("unexpected logged error", e); }
}
"""
fixture = """
static class Program {
    const string Intro = ArcSilverWolfLines.ClientIdIntro, Delivery = ArcSilverWolfLines.ClientIdDelivery;
    const long Number = ArcSilverWolfLines.PhoneNumber;
    static int count;
    static object Call(string name, params object[] args) => typeof(ArcMarketSaveTxPatch).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
    static object Begin(PlayerStore p) { var args = new object[] {p, null}; Call("Prefix", args); return args[1]; }
    static void Need(bool ok, string why) { if (!ok) throw new Exception(why); count++; }
    static void Queue(PlayerStore p, string[] ids, int[] days) {
        Need(p.futurStoreClientIdQueue.SequenceEqual(ids), "wrong customer order: " + string.Join(",", p.futurStoreClientIdQueue));
        Need(p.futurStoreClientDayQueue.SequenceEqual(days), "wrong delivery dates");
    }
    static void Main() {
        var a = new PlayerStore(); var b = new PlayerStore();
        var phone = new StorePhoneClient(); var foreignPhone = new StorePhoneClient();
        a.PhoneClientDict[Number] = phone; b.PhoneClientDict[Number] = foreignPhone;
        a.futurStoreClientIdQueue.AddRange(new[] {"native_first", Intro, "arc_foreign", Delivery, "native_last"});
        a.futurStoreClientDayQueue.AddRange(new[] {1, 2, 3, 4, 5});
        a.itemDisplayNameCache[ArcMarket.StateKey] = "old";
        object state = Begin(a);
        Queue(a, new[] {"native_first", "arc_foreign", "native_last"}, new[] {1, 3, 5});
        Need(!a.PhoneClientDict.ContainsKey(Number), "owned phone leaked into serialized view");
        var nested = Begin(b); Call("Postfix", true, nested); Call("Finalizer", null, nested);
        Need(!a.PhoneClientDict.ContainsKey(Number), "nested save restored the outer view too early");
        a.futurStoreClientIdQueue.Add("added_during_save"); a.futurStoreClientDayQueue.Add(6);
        a.itemDisplayNameCache[ArcMarket.StateKey] = "new";
        var err = new InvalidOperationException("stub native save failure");
        Need(ReferenceEquals(Call("Finalizer", err, state), err), "native error was replaced");
        Queue(a, new[] {"native_first", Intro, "arc_foreign", Delivery, "native_last", "added_during_save"}, new[] {1, 2, 3, 4, 5, 6});
        Need(ReferenceEquals(a.PhoneClientDict[Number], phone), "original phone not restored");
        Need(ReferenceEquals(b.PhoneClientDict[Number], foreignPhone), "other store phone overwritten");
        Need(a.itemDisplayNameCache[ArcMarket.StateKey] == "old", "failed save did not restore market value");
        state = Begin(a);
        var recovered = new StorePhoneClient(); a.PhoneClientDict[Number] = recovered;
        a.itemDisplayNameCache[ArcMarket.StateKey] = "committed"; Call("Postfix", true, state); Call("Finalizer", null, state);
        Need(ReferenceEquals(a.PhoneClientDict[Number], recovered), "freshly repaired phone was overwritten");
        Need(a.itemDisplayNameCache[ArcMarket.StateKey] == "committed", "valid save rolled back market state");
        a.futurStoreClientDayQueue.RemoveAt(5); state = Begin(a);
        Queue(a, new[] {"native_first", Intro, "arc_foreign", Delivery, "native_last", "added_during_save"}, new[] {1, 2, 3, 4, 5});
        Call("Finalizer", null, state);
        Console.WriteLine("Arcade save queue behavior: " + count + " assertions, 0 failed");
    }
}}
"""

with tempfile.TemporaryDirectory(prefix="arcade-save-test-") as temp:
    folder = Path(temp)
    (folder / "Test.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
        "<TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>", encoding="utf-8")
    (folder / "NuGet.Config").write_text(
        "<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
    (folder / "ArcSilverWolfLines.cs").write_bytes((repo / "src" / "ArcSilverWolfLines.cs").read_bytes())
    (folder / "Program.cs").write_text(
        support + "static class ArcSilverWolf {" + take("ArcSilverWolf.cs", "internal sealed class SaveEntries")
        + "}" + take("ArcMarket.cs", "internal static class ArcMarketSaveTxPatch") + fixture, encoding="utf-8")
    env = dict(os.environ, DOTNET_CLI_HOME=str(folder), NUGET_PACKAGES=str(folder / "packages"),
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_GENERATE_ASPNET_CERTIFICATE="false")
    subprocess.run([os.environ.get("DOTNET", "dotnet"), "run", "--project", str(folder / "Test.csproj")],
                   cwd=folder, env=env, check=True)
