using System.Net;
using System.Reflection;
using AscNet.Common.Util;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json.Linq;

namespace AscNet.Test;

internal partial class Program
{
    // TW/KR/JP/CN 4.9 SDK data. Each region's CDN key is the XBuildConfig.CDNKey in that region's launcher package
    // (PGR_Data/resources.assets, next to the package id and 4.9.0/4.9.1 versions); the rows are Kuro's live config.tab for
    // that key (Fixtures/Region/<region>49.tab, byte for byte except CR) and the notices are Kuro's live notice config.
    private static readonly (string Region, string Package, string Key, string[] Owned)[] Regions49 =
    [
        ("tw", "com.kurogame.punishing.grayraven.tw", "KaWGXt8A8wm5iqm5",
            ["DocumentVersion", "PayCallbackUrl", "AndroidPayCallbackUrl", "IosPayCallbackUrl", "ServerListStr", "LaunchModuleVersion", "KuroSDKPayCallbackUrl", "ChannelServerListStr"]),
        ("kr", "com.kurogame.punishing.grayraven.kr", "vxUrzyBXEyY1L5T8",
            ["DocumentVersion", "PayCallbackUrl", "ServerListStr", "AndroidPayCallbackUrl", "IosPayCallbackUrl", "OneStorePayCallbackUrl", "LaunchModuleVersion", "PcPayCallbackUrl", "ChannelServerListStr"]),
        ("jp", "com.kurogame.punishing.grayraven.jp", "u6ubWH4wy50y8LDz",
            ["DocumentVersion", "PayCallbackUrl", "ServerListStr", "AndroidPayCallbackUrl", "IosPayCallbackUrl", "LaunchModuleVersion", "GooglePointOrderUrl", "PcPayCallbackUrl", "ChannelServerListStr"]),
        ("cn", "com.kurogame.haru.kuro", "tAWC541FSRl5WHwq",
            ["DocumentVersion", "PayCallbackUrl", "ServerListStr", "LaunchModuleVersion", "ChannelServerListStr"]),
    ];

    private static async Task ValidateRegions49()
    {
        Type controller = Type.GetType("AscNet.SDKServer.Controllers.ConfigController, AscNet.SDKServer", throwOnError: true)!;
        MethodInfo handle = RequiredMethod(controller, "HandleConfigRequest", BindingFlags.Static | BindingFlags.NonPublic, [typeof(HttpContext)]);
        string Serve(string package, string version, string? cdnKey)
        {
            DefaultHttpContext context = new();
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("127.0.0.1:8080");
            context.Request.RouteValues["package"] = package;
            context.Request.RouteValues["version"] = version;
            if (cdnKey is not null)
                context.Request.RouteValues["cdnKey"] = cdnKey;
            return (string)handle.Invoke(null, [context])!;
        }

        HashSet<string> skipIds = File.ReadLines(ResourcePath("table", "client", "functional", "SkipFunctional.tsv"))
            .Skip(1).Select(line => line.Split('\t')[0]).ToHashSet();
        string noticeRoot = Path.GetDirectoryName(ResourcePath("Configs", "Notices", "4.9.0", "LoginNotice.json"))!;
        await using WebApplication app = CreateConfigControllerTestApp();
        await app.StartAsync();
        try
        {
            using HttpClient client = new() { BaseAddress = new Uri(BoundAddress(app)) };
            foreach ((string region, string package, string key, string[] owned) in Regions49)
            {
                foreach (string? cdnKey in new[] { null, key })
                {
                    // 4.9.0 is the client's XInfo.Version (skip shortcut: Application == Document == LaunchModule).
                    AssertRegionTabMatchesRetail(Serve(package, "4.9.0", cdnKey), $"{region}49", $"{region} 4.9.0", owned,
                        new() { ["DocumentVersion"] = "4.9.0", ["LaunchModuleVersion"] = "4.9.0" });
                    string served491 = Serve(package, "4.9.1", cdnKey);
                    foreach (string row in new[] { "ApplicationVersion\tstring\t4.9.1", "DocumentVersion\tstring\t4.9.1", "LaunchModuleVersion\tstring\t4.9.1" })
                        if (!served491.Contains(row, StringComparison.Ordinal))
                            throw new InvalidDataException($"{region} 4.9.1 config.tab lost row '{row}'.");

                    // The Android client asks for the same file under the "android" platform segment
                    // (XLaunchUpdatePlatform._GetPlatformPath in the launch Lua). The rows are the standalone ones,
                    // except the gate rows: the Android client logs in through /api/Login/Login-<region>-android so
                    // the server learns its region (ClientRegions), and ConfigController rewrites those two rows.
                    if (cdnKey is not null)
                    {
                        string standaloneTab = await client.GetStringAsync($"/prod/client/config/{cdnKey}/{package}/4.9.0/standalone/config.tab");
                        string androidTab = await client.GetStringAsync($"/prod/client/config/{cdnKey}/{package}/4.9.0/android/config.tab");
                        string[] androidRows = androidTab.Split('\n').Select(row => row.TrimEnd('\r')).ToArray();
                        foreach (string row in standaloneTab.Split('\n').Select(row => row.TrimEnd('\r')))
                        {
                            if (row.Length == 0
                                || row.StartsWith("ServerListStr\t", StringComparison.Ordinal)
                                || row.StartsWith("ChannelServerListStr\t", StringComparison.Ordinal))
                                continue;
                            if (!androidRows.Contains(row, StringComparer.Ordinal))
                                throw new InvalidDataException($"{region} 4.9 android config.tab lost row '{row}'.");
                        }
                        string? androidGateRow = androidRows.FirstOrDefault(row => row.StartsWith("ServerListStr\t", StringComparison.Ordinal));
                        AssertEqual(true, androidGateRow is not null && androidGateRow.Contains("-android", StringComparison.Ordinal),
                            $"{region} 4.9 android config.tab points at the Android gate");
                    }
                }

                // The region's own notice set is served, not the EN 4.9.0 one.
                string regionRoot = Path.Combine(noticeRoot, package);
                string prefix = $"/prod/client/notice/config/{key}/{package}/4.9.0/";
                foreach (string name in new[] { "LoginNotice", "GameNotice", "ScrollTextNotice", "ScrollPicNotice", "SecondMenuNotice" })
                {
                    string body = await client.GetStringAsync($"{prefix}{name}.json");
                    AssertEqual(ExpectedNoticeBody(name, region, File.ReadAllText(Path.Combine(regionRoot, $"{name}.json"))), body, $"{region} 4.9 {name} served from its region set");
                    if (body == File.ReadAllText(Path.Combine(noticeRoot, $"{name}.json")))
                        throw new InvalidDataException($"{region} 4.9 {name} fell back to the EN set.");
                }
                // The Android client has no notice routes of its own: it reaches the CDN through the launcher's relay,
                // so this server only answers its config.tab. The platform segment must therefore stay a 404 here.
                using (HttpResponseMessage androidNotice = await client.GetAsync($"/prod/client/notice/{key}/{package}/4.9.0/android/LoginNotice.json"))
                    AssertEqual(HttpStatusCode.NotFound, androidNotice.StatusCode, $"{region} 4.9 android notice is not served here");

                // CN publishes a PopUpPicNotice; the other regions 404 upstream and keep the empty notice.
                string popUp = await client.GetStringAsync($"{prefix}PopUpPicNotice.json");
                AssertEqual(region == "cn" ? File.ReadAllText(Path.Combine(regionRoot, "PopUpPicNotice.json")) : "null", popUp, $"{region} 4.9 PopUpPicNotice");

                JObject scrollPic = JObject.Parse(File.ReadAllText(Path.Combine(regionRoot, "ScrollPicNotice.json")));
                foreach (JObject entry in scrollPic.Value<JArray>("Content")!.Cast<JObject>())
                {
                    string picAddr = RequiredNonEmptyString(entry, "PicAddr", $"{region} 4.9 ScrollPicNotice content");
                    if (!File.Exists(Path.Combine(regionRoot, picAddr)))
                        throw new FileNotFoundException($"{region} 4.9 ScrollPicNotice image missing: {picAddr}");
                    using HttpResponseMessage pic = await client.GetAsync("/prod/" + picAddr);
                    AssertEqual(HttpStatusCode.OK, pic.StatusCode, $"{region} 4.9 picture {picAddr}");
                }
                foreach (string name in new[] { "ScrollPicNotice", "SecondMenuNotice" })
                    foreach (JObject entry in JObject.Parse(File.ReadAllText(Path.Combine(regionRoot, $"{name}.json"))).Value<JArray>("Content")!.Cast<JObject>())
                        if (entry.Value<string>("JumpType") == "2" && !skipIds.Contains(entry.Value<string>("JumpAddr")!))
                            throw new InvalidDataException($"{region} 4.9 {name} jumps to unknown SkipId {entry.Value<string>("JumpAddr")}.");
                await AssertNoticeHtmlSynced(client, regionRoot, $"{region} 4.9");
            }

            // The CN Android package (com.kurogame.haru.hero) has no curated config.tab rows locally, so it takes the generated
            // rows: they must keep the CN gate and the CN CDN family, or the client would log in as EN and download from EN.
            using (HttpResponseMessage heroTab = await client.GetAsync("/prod/client/config/tAWC541FSRl5WHwq/com.kurogame.haru.hero/4.9.1/android/config.tab"))
            {
                AssertEqual(HttpStatusCode.OK, heroTab.StatusCode, "CN android 4.9.1 config.tab");
                string heroBody = await heroTab.Content.ReadAsStringAsync();
                foreach (string expected in new[] { "/api/Login/Login-cn", "prod-zspns-txcdn.kurogame.com", "ApplicationVersion\tstring\t4.9.1" })
                    if (!heroBody.Contains(expected, StringComparison.Ordinal))
                        throw new InvalidDataException($"CN android 4.9.1 config.tab lost '{expected}'.");
            }

            // 4.9.1 has no notice set of its own and the CN Android package has no set either: the newest published set and
            // the CN sibling package's set are used, not the version-wide (EN) one.
            AssertEqual(ExpectedNoticeBody("LoginNotice", "cn", File.ReadAllText(Path.Combine(noticeRoot, "com.kurogame.haru.kuro", "LoginNotice.json"))),
                await client.GetStringAsync("/prod/client/notice/tAWC541FSRl5WHwq/com.kurogame.haru.hero/4.9.1/standalone/LoginNotice.json"),
                "CN android package 4.9.1 LoginNotice reuses the CN 4.9.0 set");
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
