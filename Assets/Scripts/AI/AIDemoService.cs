using System;
using System.Collections;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>Only the local/hosted application service is contacted by the player. No provider secret enters Unity.</summary>
public static class AIDemoService
{
    [Serializable] public sealed class Settings { public string serviceUrl = "http://127.0.0.1:8787"; public string accessToken = ""; }
    [Serializable] public sealed class Health { public string status, model; public bool aiConfigured; public double totalUsd, budgetUsd; }
    [Serializable] public sealed class ErrorInfo { public string code; public string message; }
    [Serializable] sealed class ErrorEnvelope { public ErrorInfo error; }
    [Serializable] public sealed class SaveRequest
    {
        public string code, name, description, thumbnailBase64, currentStructure;
        public bool isExample;
        public DesignSpec design;
    }
    [Serializable] public sealed class SharedDesign
    {
        public string shareId, code, name, description, createdUtc;
        public bool isExample;
        public DesignSpec design;
    }
    [Serializable] public sealed class ChatRequest
    {
        public string message, imageBase64, imageMime, conversationId;
        public DesignSpec currentDesign;
        public string currentStructure;
        public string renderBase64, renderMime;
        public bool clearImage;
        public bool currentDesignIsAuthoritative;
    }
    [Serializable] public sealed class ChatResponse
    {
        public string conversationId, message;
        public DesignSpec design;
        public double usageUsd, totalUsageUsd;
    }
    static Settings _settings;
    public static Settings Configuration
    {
        get
        {
            if (_settings != null) return _settings;
            _settings = new Settings();
            string path = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "neospace-service.json");
            try { if (File.Exists(path)) _settings = JsonUtility.FromJson<Settings>(File.ReadAllText(path)) ?? _settings; }
            catch { Debug.LogWarning("[AI Design] Could not read neospace-service.json; using the local demo service."); }
            if (!Uri.TryCreate(_settings.serviceUrl, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
                _settings.serviceUrl = "http://127.0.0.1:8787";
            _settings.serviceUrl = _settings.serviceUrl.TrimEnd('/');
            return _settings;
        }
    }
    public static bool IsLocal => Uri.TryCreate(Configuration.serviceUrl, UriKind.Absolute, out var uri) && uri.IsLoopback;
    public static bool IsShortCode(string value) => value != null && Regex.IsMatch(value.Trim().ToUpperInvariant(), "^NS-[A-Z0-9]{4}-[A-Z0-9]{4}(?:-[A-Z0-9]{4})?$");

    // JsonUtility serializes null nested serializable classes as empty objects.
    // At the service boundary, null means there is no authoritative design;
    // preserve it for new chats, manual designs and clarification responses.
    static readonly JsonSerializerSettings WireSettings = new JsonSerializerSettings
    {
        NullValueHandling = NullValueHandling.Include,
        TypeNameHandling = TypeNameHandling.None,
        MaxDepth = 64
    };
    public static string SerializeRequest(object body) => JsonConvert.SerializeObject(body, WireSettings);
    public static T DeserializeResponse<T>(string json) => JsonConvert.DeserializeObject<T>(json, WireSettings);

    public static IEnumerator Request<T>(string path, object body, Action<T, string> completed, int timeoutSeconds = 120) where T : class
    {
        using var request = new UnityWebRequest(Configuration.serviceUrl + path, body == null ? "GET" : "POST");
        request.downloadHandler = new DownloadHandlerBuffer();
        request.timeout = timeoutSeconds;
        if (body != null)
        {
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(SerializeRequest(body)));
            request.SetRequestHeader("Content-Type", "application/json");
        }
        if (!string.IsNullOrWhiteSpace(Configuration.accessToken))
            request.SetRequestHeader("Authorization", "Bearer " + Configuration.accessToken);
        yield return request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
        {
            string error = request.responseCode == 0
                ? "Cannot reach the design service. Start Backend/start-local.ps1 on this PC, then try again."
                : "The design service could not complete this request (" + request.responseCode + ").";
            try
            {
                var envelope = DeserializeResponse<ErrorEnvelope>(request.downloadHandler.text);
                if (!string.IsNullOrWhiteSpace(envelope?.error?.message)) error = envelope.error.message;
            }
            catch { }
            completed?.Invoke(null, error);
            yield break;
        }
        T result = null;
        string parseError = null;
        try { result = DeserializeResponse<T>(request.downloadHandler.text); }
        catch { parseError = "The design service returned an unreadable response."; }
        if (result == null) parseError ??= "The design service returned an empty response.";
        completed?.Invoke(result, parseError);
    }

    public static IEnumerator Save(SaveRequest payload, Action<SharedDesign, string> completed)
    {
        yield return Request<SharedDesign>("/v1/designs", payload, (result, error) =>
        {
            if (error == null)
            {
                if (result == null || !IsShortCode(result.shareId) || result.code != payload.code?.Trim() || !ValidPayload(result.code))
                { completed?.Invoke(null, "The service did not return the exact saved design. Keep the full backup code and try again."); return; }
                Cache(result);
            }
            completed?.Invoke(result, error);
        }, 25);
    }
    public static IEnumerator Resolve(string code, Action<SharedDesign, string> completed)
    {
        string key = code.Trim().ToUpperInvariant();
        if (!IsShortCode(key)) { completed?.Invoke(null, "That is not a short design code."); yield break; }
        var cached = ReadCache(key);
        if (cached != null) { completed?.Invoke(cached, null); yield break; }
        yield return Request<SharedDesign>("/v1/designs/" + UnityWebRequest.EscapeURL(key), null, (result, error) =>
        {
            if (error == null && result != null)
            {
                if (result.shareId != key || !ValidPayload(result.code))
                { completed?.Invoke(null, "The shared design failed validation."); return; }
                Cache(result);
            }
            completed?.Invoke(result, error);
        }, 25);
    }
    static bool ValidPayload(string code)
    {
        try
        {
            if (SpaceCodec.LooksLikeSpaceCode(code)) { SpaceCodec.Decode(code); return true; }
            return ConfigurationCode.Validate(code).IsValid;
        }
        catch { return false; }
    }
    static string CachePath(string id) => Path.Combine(Application.persistentDataPath, "SharedDesigns", id + ".json");
    static SharedDesign ReadCache(string id)
    {
        try
        {
            var path = CachePath(id);
            if (!File.Exists(path)) return null;
            var value = JsonUtility.FromJson<SharedDesign>(File.ReadAllText(path));
            return value != null && value.shareId == id && ValidPayload(value.code) ? value : null;
        }
        catch { return null; }
    }
    static void Cache(SharedDesign value)
    {
        if (!IsShortCode(value.shareId) || !ValidPayload(value.code)) return;
        try
        {
            string path = CachePath(value.shareId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(value));
        }
        catch { Debug.LogWarning("[AI Design] The shared design opened, but could not be cached on this device."); }
    }
}
