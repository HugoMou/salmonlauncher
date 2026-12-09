// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SL.Core.Account;

/// <summary>
/// 第三方 OAuth 身份（Google / GitHub）。这是“社区身份”，用于皮肤站、联机大厅等联动功能；
/// 它不是 Minecraft 正版账户，不能直接用来启动游戏。
/// </summary>
public sealed record OAuthProfile
{
    /// <summary>提供方 id（"google" / "github"）。</summary>
    public string Provider { get; init; } = "";

    /// <summary>提供方侧的稳定用户 id。</summary>
    public string UserId { get; init; } = "";

    /// <summary>用户名（Google 为姓名，GitHub 为 login）。</summary>
    public string UserName { get; init; } = "";

    /// <summary>展示名（优先取提供方返回的显示名）。</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>头像地址。</summary>
    public string AvatarUrl { get; init; } = "";

    /// <summary>邮箱（提供方返回时才非空）。</summary>
    public string Email { get; init; } = "";

    /// <summary>访问令牌（只保存在本机）。</summary>
    public string AccessToken { get; init; } = "";

    /// <summary>刷新令牌（Google 返回，GitHub 设备码流程一般不返回）。</summary>
    public string RefreshToken { get; init; } = "";

    /// <summary>访问令牌过期时间（UTC）。</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>保存时间。</summary>
    public DateTimeOffset SavedAt { get; init; } = DateTimeOffset.Now;
}

/// <summary>第三方登录失败（网络、配置、授权被拒等）。</summary>
public sealed class OAuthException(string message) : Exception(message);

/// <summary>
/// 第三方 OAuth 登录（设备码流程）：
/// Google  —— OAuth 2.0 Device Authorization Grant（https://oauth2.googleapis.com/device/code）
/// GitHub  —— Device flow（https://github.com/login/device/code）
///
/// 两种提供方都要求一个 OAuth 应用的 client id。client id 是公开值，可以写进环境变量
/// （SL_OAUTH_GOOGLE_CLIENT_ID / SL_OAUTH_GITHUB_CLIENT_ID），也可以在界面里填一次，
/// 之后保存在 <数据目录>/config/oauth.json。没有任何 client id 时这里会明确报错，不会静默失败。
/// </summary>
public static class ThirdPartyAuth
{
    public const string Google = "google";
    public const string GitHub = "github";

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SalmonLauncher/0.3 (SalmonLauncher Launcher)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    /// <summary>支持的提供方 id。</summary>
    public static IReadOnlyList<string> Providers { get; } = [Google, GitHub];

    /// <summary>提供方展示名。</summary>
    public static string DisplayName(string provider) => provider switch
    {
        Google => "Google",
        GitHub => "GitHub",
        _ => provider,
    };

    /// <summary>环境变量名（用于外部注入 client id）。</summary>
    public static string EnvName(string provider) => provider switch
    {
        Google => "SL_OAUTH_GOOGLE_CLIENT_ID",
        GitHub => "SL_OAUTH_GITHUB_CLIENT_ID",
        _ => "SL_OAUTH_CLIENT_ID",
    };

    // ------------------------------------------------------------ client id 配置

    /// <summary>读取某个提供方的 client id；没有配置时返回 null。</summary>
    public static string? ClientId(string provider)
    {
        try
        {
            var env = Environment.GetEnvironmentVariable(EnvName(provider));
            if (!string.IsNullOrWhiteSpace(env))
                return env.Trim();
        }
        catch
        {
            // 环境不可读时退回到配置文件
        }

        var map = LoadConfig();
        return map.TryGetValue(provider, out var id) && !string.IsNullOrWhiteSpace(id) ? id.Trim() : null;
    }

    /// <summary>保存某个提供方的 client id 到配置文件。</summary>
    public static void SetClientId(string provider, string clientId)
    {
        var map = LoadConfig();
        var clean = (clientId ?? "").Trim();
        if (clean.Length == 0)
            map.Remove(provider);
        else
            map[provider] = clean;
        SaveConfig(map);
    }

    /// <summary>配置文件路径：<数据目录>/config/oauth.json。</summary>
    public static string ConfigPath() => Path.Combine(Boot.Runtime.Root, "config", "oauth.json");

    private static Dictionary<string, string> LoadConfig()
    {
        try
        {
            var path = ConfigPath();
            if (!File.Exists(path))
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            return map is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void SaveConfig(Dictionary<string, string> map)
    {
        var path = ConfigPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }

    private static string RequireClientId(string provider)
    {
        var id = ClientId(provider);
        if (string.IsNullOrWhiteSpace(id))
            throw new OAuthException(
                $"尚未配置 {DisplayName(provider)} 的 OAuth 客户端 ID。请点「配置 {DisplayName(provider)} 客户端」填写一次," +
                $"或设置环境变量 {EnvName(provider)}。");
        return id;
    }

    // ------------------------------------------------------------ 设备码流程

    /// <summary>申请设备码：返回 (用户码, 设备码, 验证页地址, 轮询间隔秒)。</summary>
    public static async Task<(string UserCode, string DeviceCode, string VerificationUri, int IntervalSeconds)> StartAsync(
        string provider, CancellationToken ct = default)
    {
        var clientId = RequireClientId(provider);

        using var req = new HttpRequestMessage(HttpMethod.Post, DeviceCodeUrl(provider))
        {
            Content = BuildForm(
                ("client_id", clientId),
                ("scope", ScopeOf(provider))),
        };

        using var doc = await SendJsonAsync(req, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var err))
            throw new OAuthException($"{DisplayName(provider)} 设备码申请失败:" + (err.GetString() ?? ""));

        var interval = root.TryGetProperty("interval", out var it) && it.TryGetInt32(out var iv) ? iv : 5;
        var uri = root.TryGetProperty("verification_uri", out var vu) ? vu.GetString() ?? ""
            : root.TryGetProperty("verification_url", out var vu2) ? vu2.GetString() ?? ""
            : "";
        var userCode = root.TryGetProperty("user_code", out var uc) ? uc.GetString() ?? "" : "";
        var deviceCode = root.TryGetProperty("device_code", out var dc) ? dc.GetString() ?? "" : "";
        if (userCode.Length == 0 || deviceCode.Length == 0)
            throw new OAuthException($"{DisplayName(provider)} 返回的设备码响应不完整(缺少 user_code 或 device_code)。");

        return (userCode, deviceCode, uri, Math.Clamp(interval, 3, 15));
    }

    private enum PollState { Pending, Denied, Done }

    private static async Task<(PollState State, string? Access, string? Refresh, int ExpiresIn)> PollOnceAsync(
        string provider, string deviceCode, CancellationToken ct)
    {
        var clientId = RequireClientId(provider);

        using var req = new HttpRequestMessage(HttpMethod.Post, TokenUrl(provider))
        {
            Content = BuildForm(
                ("client_id", clientId),
                ("device_code", deviceCode),
                ("grant_type", "urn:ietf:params:oauth:grant-type:device_code")),
        };

        using var doc = await SendJsonAsync(req, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var err))
        {
            var code = err.GetString() ?? "";
            if (code is "authorization_pending" or "slow_down")
                return (PollState.Pending, null, null, 0);
            return (PollState.Denied, null, null, 0);
        }

        var access = root.TryGetProperty("access_token", out var at) ? at.GetString() : null;
        if (string.IsNullOrEmpty(access))
            return (PollState.Pending, null, null, 0);

        var refresh = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
        var expires = root.TryGetProperty("expires_in", out var ei) && ei.TryGetInt32(out var ev) ? ev : 3600;
        return (PollState.Done, access, refresh, expires);
    }

    /// <summary>轮询授权结果，拿到令牌后再读取用户档案。</summary>
    public static async Task<OAuthProfile> LoginAsync(
        string provider,
        string deviceCode,
        int intervalSeconds,
        int maxSeconds,
        Action<string>? step = null,
        CancellationToken ct = default)
    {
        string? access = null;
        string? refresh = null;
        var expiresIn = 3600;
        var deadline = DateTimeOffset.Now.AddSeconds(maxSeconds);

        while (DateTimeOffset.Now < deadline)
        {
            PollState state;
            try
            {
                (state, access, refresh, expiresIn) = await PollOnceAsync(provider, deviceCode, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // 轮询期间的网络抖动不终止等待：一直重试到截止时间。
                state = PollState.Pending;
            }

            if (state == PollState.Done)
                break;
            if (state == PollState.Denied)
                throw new OAuthException($"{DisplayName(provider)} 授权被拒绝或已过期;请重新发起登录。");

            await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), ct).ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(access))
            throw new OAuthException("等待授权超时;请重新发起登录。");

        step?.Invoke($"正在读取 {DisplayName(provider)} 档案…");
        var profile = await FetchProfileAsync(provider, access, ct).ConfigureAwait(false);
        return profile with
        {
            AccessToken = access,
            RefreshToken = refresh ?? "",
            ExpiresAt = DateTimeOffset.Now.AddSeconds(expiresIn),
        };
    }

    /// <summary>读取用户档案（Google userinfo / GitHub user API）。</summary>
    private static async Task<OAuthProfile> FetchProfileAsync(string provider, string accessToken, CancellationToken ct)
    {
        if (provider == Google)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var doc = await SendJsonAsync(req, ct).ConfigureAwait(false);
            var root = doc.RootElement;

            var sub = root.TryGetProperty("sub", out var s) ? s.GetString() ?? "" : "";
            var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var email = root.TryGetProperty("email", out var e) ? e.GetString() ?? "" : "";
            var picture = root.TryGetProperty("picture", out var p) ? p.GetString() ?? "" : "";
            if (sub.Length == 0)
                throw new OAuthException("读取 Google 档案失败:响应缺少 sub 字段。");

            return new OAuthProfile
            {
                Provider = Google,
                UserId = sub,
                UserName = name.Length > 0 ? name : email,
                DisplayName = name,
                AvatarUrl = picture,
                Email = email,
            };
        }

        if (provider == GitHub)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var doc = await SendJsonAsync(req, ct).ConfigureAwait(false);
            var root = doc.RootElement;

            var id = root.TryGetProperty("id", out var i) ? i.ToString() : "";
            var login = root.TryGetProperty("login", out var l) ? l.GetString() ?? "" : "";
            var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var avatar = root.TryGetProperty("avatar_url", out var a) ? a.GetString() ?? "" : "";
            var email = root.TryGetProperty("email", out var e) ? e.GetString() ?? "" : "";
            if (id.Length == 0 || login.Length == 0)
                throw new OAuthException("读取 GitHub 档案失败:响应缺少 id 或 login 字段。");

            return new OAuthProfile
            {
                Provider = GitHub,
                UserId = id,
                UserName = login,
                DisplayName = name.Length > 0 ? name : login,
                AvatarUrl = avatar,
                Email = email,
            };
        }

        throw new OAuthException("不支持的第三方登录:" + provider);
    }

    // ------------------------------------------------------------ 各提供方参数

    private static string DeviceCodeUrl(string provider) => provider switch
    {
        Google => "https://oauth2.googleapis.com/device/code",
        GitHub => "https://github.com/login/device/code",
        _ => throw new OAuthException("不支持的第三方登录:" + provider),
    };

    private static string TokenUrl(string provider) => provider switch
    {
        Google => "https://oauth2.googleapis.com/token",
        GitHub => "https://github.com/login/oauth/access_token",
        _ => throw new OAuthException("不支持的第三方登录:" + provider),
    };

    private static string ScopeOf(string provider) => provider switch
    {
        Google => "openid profile email",
        GitHub => "read:user user:email",
        _ => throw new OAuthException("不支持的第三方登录:" + provider),
    };

    // ------------------------------------------------------------ 基础设施

    private static FormUrlEncodedContent BuildForm(params (string Key, string Value)[] fields)
        => new(fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)));

    private static async Task<JsonDocument> SendJsonAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode && bytes.Length == 0)
            throw new OAuthException($"HTTP {(int)resp.StatusCode} @ {req.RequestUri?.Host}");
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            var preview = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200));
            throw new OAuthException($"非 JSON 响应 HTTP {(int)resp.StatusCode} @ {req.RequestUri?.Host}: {preview}");
        }
    }
}
