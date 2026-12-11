using Kazo.Os.AppSdk.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Apps;
using Kazo.Os.AppSdk.Clipboard;
using Kazo.Os.AppSdk.IO;
using Kazo.Os.AppSdk.Net;
using Kazo.Os.Simulation.Abstractions.FileSystem;
using Kazo.Os.Simulation.Abstractions.Gateways;
using Kazo.Os.Simulation.Abstractions.Processes;
using Kazo.Os.Simulation.Abstractions.Sessions;

namespace Kazo.Os.Platform.WorkerHost.Protocol;

/// <summary>
/// Explicit wire format of every value a remote gateway sends or receives (ADR 0070, section 4).
/// </summary>
/// <remarks>
/// <para>
/// Written by hand rather than with reflection-based serialization: the contracts validate in their
/// constructors and several are built only through factories (<see cref="FileSystemResult{T}"/>,
/// <see cref="FileSystemTransactionResult"/>, <see cref="KazoNetworkResult{T}"/>), and the project
/// is trim-analyzed. Each type is rebuilt on the other side through its public constructor or
/// factory, so a value that crosses the boundary is exactly as valid as the original.
/// </para>
/// <para>Enums travel as their numeric values; times as ISO 8601 round-trip strings.</para>
/// </remarks>
internal static class WireCodec
{
    // ---- Primitives ---------------------------------------------------------------------------

    public static void WriteTime(Utf8JsonWriter writer, string name, DateTimeOffset value) =>
        writer.WriteString(name, value.ToString("O", CultureInfo.InvariantCulture));

    public static DateTimeOffset ReadTime(JsonElement element, string name) =>
        DateTimeOffset.Parse(element.GetString(name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public static void WriteStrings(Utf8JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WriteStartArray(name);
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    public static string[] ReadStrings(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Select(static item => item.GetString() ?? string.Empty)]
            : [];

    public static void WritePairs(Utf8JsonWriter writer, string name, IEnumerable<KeyValuePair<string, string>> pairs)
    {
        writer.WriteStartArray(name);
        foreach (KeyValuePair<string, string> pair in pairs)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(pair.Key);
            writer.WriteStringValue(pair.Value);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
    }

    public static KeyValuePair<string, string>[] ReadPairs(JsonElement element) =>
        [.. element.EnumerateArray().Select(static pair => new KeyValuePair<string, string>(pair[0].GetString()!, pair[1].GetString()!))];

    public static void WriteDictionary(Utf8JsonWriter writer, string name, IEnumerable<KeyValuePair<string, string>> values)
    {
        writer.WriteStartObject(name);
        foreach (KeyValuePair<string, string> pair in values)
        {
            writer.WriteString(pair.Key, pair.Value);
        }

        writer.WriteEndObject();
    }

    public static Dictionary<string, string> ReadDictionary(JsonElement element, string name)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (element.TryGetProperty(name, out JsonElement map) && map.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in map.EnumerateObject())
            {
                values[property.Name] = property.Value.GetString() ?? string.Empty;
            }
        }

        return values;
    }

    // ---- Filesystem: values --------------------------------------------------------------------

    public static VirtualPath ReadPath(JsonElement element, string name) => VirtualPath.Parse(element.GetString(name));

    public static VirtualPath? ReadOptionalPath(JsonElement element, string name) =>
        element.GetOptionalString(name) is { } value ? VirtualPath.Parse(value) : null;

    public static void WriteMetadata(Utf8JsonWriter writer, string name, FileSystemEntryMetadata metadata)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("k", (int)metadata.Kind);
        writer.WriteString("id", metadata.Id.ToString());
        writer.WriteString("o", metadata.OwnerId);
        writer.WriteString("g", metadata.GroupId);
        writer.WriteNumber("m", metadata.Permissions.Mode);
        WriteTime(writer, "c", metadata.Timestamps.CreatedAtUtc);
        WriteTime(writer, "w", metadata.Timestamps.ContentModifiedAtUtc);
        WriteTime(writer, "x", metadata.Timestamps.MetadataChangedAtUtc);
        writer.WriteNumber("r", metadata.Revision);
        switch (metadata)
        {
            case FileMetadata file:
                writer.WriteNumber("l", file.Length);
                writer.WriteString("mt", file.MediaType);
                break;
            case SymbolicLinkMetadata link:
                writer.WriteString("tg", link.Target);
                break;
        }

        writer.WriteEndObject();
    }

    public static FileSystemEntryMetadata ReadMetadata(JsonElement element)
    {
        FileSystemEntryId id = FileSystemEntryId.Parse(element.GetString("id"));
        string owner = element.GetString("o");
        string group = element.GetString("g");
        FileSystemPermissions permissions = FileSystemPermissions.FromMode((ushort)element.GetInt32("m"));
        FileSystemTimestamps timestamps = new(ReadTime(element, "c"), ReadTime(element, "w"), ReadTime(element, "x"));
        long revision = element.GetInt64("r");
        return (FileSystemEntryKind)element.GetInt32("k") switch
        {
            FileSystemEntryKind.File => new FileMetadata(id, owner, group, permissions, timestamps, revision, element.GetInt64("l"), element.GetString("mt")),
            FileSystemEntryKind.Directory => new DirectoryMetadata(id, owner, group, permissions, timestamps, revision),
            FileSystemEntryKind.SymbolicLink => new SymbolicLinkMetadata(id, owner, group, permissions, timestamps, revision, element.GetString("tg")),
            FileSystemEntryKind.CharacterDevice => new CharacterDeviceMetadata(id, owner, group, permissions, timestamps, revision),
            FileSystemEntryKind kind => throw new JsonException($"Unknown entry kind {kind}.")
        };
    }

    public static void WriteSnapshot(Utf8JsonWriter writer, string name, FileSystemEntrySnapshot snapshot)
    {
        writer.WriteStartObject(name);
        writer.WriteString("p", snapshot.Path.Value);
        WriteMetadata(writer, "md", snapshot.Metadata);
        writer.WriteEndObject();
    }

    public static FileSystemEntrySnapshot ReadSnapshot(JsonElement element) =>
        new(ReadPath(element, "p"), ReadMetadata(element.GetProperty("md")));

    public static void WriteError(Utf8JsonWriter writer, string name, FileSystemError error)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("op", (int)error.Operation);
        writer.WriteNumber("c", (int)error.Code);
        if (error.Path is { } path)
        {
            writer.WriteString("p", path.Value);
        }

        if (error.RelatedPath is { } related)
        {
            writer.WriteString("rp", related.Value);
        }

        if (error.RequiredCapability is { } capability)
        {
            writer.WriteString("cap", capability);
        }

        writer.WriteEndObject();
    }

    public static FileSystemError ReadError(JsonElement element) => new(
        (FileSystemOperation)element.GetInt32("op"),
        (FileSystemErrorCode)element.GetInt32("c"),
        ReadOptionalPath(element, "p"),
        ReadOptionalPath(element, "rp"),
        element.GetOptionalString("cap"));

    public static void WriteDescriptor(Utf8JsonWriter writer, string name, FileSystemContentDescriptor descriptor)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("k", (int)descriptor.Kind);
        writer.WriteString("mt", descriptor.MediaType);
        if (descriptor.EncodingName is { } encoding)
        {
            writer.WriteString("enc", encoding);
        }

        writer.WriteEndObject();
    }

    public static FileSystemContentDescriptor ReadDescriptor(JsonElement element) =>
        (FileSystemContentKind)element.GetInt32("k") == FileSystemContentKind.Text
            ? FileSystemContentDescriptor.Text(element.GetString("mt"), element.GetOptionalString("enc") ?? "utf-8")
            : FileSystemContentDescriptor.Binary(element.GetString("mt"));

    /// <summary>Writes a result of type <typeparamref name="T"/>: <c>ok</c>, then <c>v</c> or <c>err</c>.</summary>
    public static void WriteResult<T>(Utf8JsonWriter writer, FileSystemResult<T> result, Action<Utf8JsonWriter, T> writeValue)
        where T : notnull
    {
        writer.WriteBoolean("ok", result.Succeeded);
        if (result.Succeeded)
        {
            writeValue(writer, result.Value!);
        }
        else
        {
            WriteError(writer, "err", result.Error!);
        }
    }

    public static FileSystemResult<T> ReadResult<T>(JsonElement element, Func<JsonElement, T> readValue)
        where T : notnull =>
        element.GetFlag("ok")
            ? FileSystemResult<T>.Success(readValue(element))
            : FileSystemResult<T>.Failure(ReadError(element.GetProperty("err")));

    public static void WriteDirectory(Utf8JsonWriter writer, FileSystemDirectorySnapshot snapshot)
    {
        writer.WriteString("p", snapshot.Path.Value);
        writer.WriteNumber("r", snapshot.Revision);
        writer.WriteStartArray("e");
        foreach (FileSystemDirectoryItem item in snapshot.Entries)
        {
            writer.WriteStartObject();
            writer.WriteString("n", item.Name.Value);
            WriteMetadata(writer, "md", item.Metadata);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static FileSystemDirectorySnapshot ReadDirectory(JsonElement element) => new(
        ReadPath(element, "p"),
        element.GetInt64("r"),
        [.. element.GetProperty("e").EnumerateArray().Select(static item =>
            new FileSystemDirectoryItem(FileSystemEntryName.Parse(item.GetString("n")), ReadMetadata(item.GetProperty("md"))))]);

    public static void WriteMutation(Utf8JsonWriter writer, FileSystemMutationResult result)
    {
        FileSystemTransactionResult transaction = result.Transaction;
        writer.WriteString("tx", transaction.TransactionId.ToString("N"));
        writer.WriteNumber("s", (int)transaction.Status);
        WriteStrings(writer, "a", transaction.AffectedEntryIds.Select(static id => id.ToString()));
        if (transaction.Error is { } error)
        {
            WriteError(writer, "err", error);
        }

        if (result.Entry is { } entry)
        {
            WriteSnapshot(writer, "en", entry);
        }
    }

    public static FileSystemMutationResult ReadMutation(JsonElement element)
    {
        Guid id = Guid.ParseExact(element.GetString("tx"), "N");
        FileSystemTransactionResult transaction = (FileSystemTransactionStatus)element.GetInt32("s") switch
        {
            FileSystemTransactionStatus.Committed => FileSystemTransactionResult.Committed(
                id, ReadStrings(element, "a").Select(FileSystemEntryId.Parse)),
            FileSystemTransactionStatus.Cancelled => FileSystemTransactionResult.Cancelled(id, ReadError(element.GetProperty("err"))),
            _ => FileSystemTransactionResult.Rejected(id, ReadError(element.GetProperty("err")))
        };
        FileSystemEntrySnapshot? entry = element.GetOptional("en") is { } snapshot ? ReadSnapshot(snapshot) : null;
        return new FileSystemMutationResult(transaction, entry);
    }

    // ---- Filesystem: requests -----------------------------------------------------------------

    public static void WriteRead(Utf8JsonWriter writer, FileSystemReadRequest request)
    {
        writer.WriteString("p", request.Path.Value);
        writer.WriteNumber("lb", (int)request.LinkBehavior);
    }

    public static FileSystemReadRequest ReadRead(JsonElement element) =>
        new(ReadPath(element, "p"), (FileSystemLinkBehavior)element.GetInt32("lb"));

    public static void WriteEnumerate(Utf8JsonWriter writer, FileSystemEnumerateRequest request)
    {
        writer.WriteString("p", request.Path.Value);
        writer.WriteNumber("lb", (int)request.LinkBehavior);
    }

    public static FileSystemEnumerateRequest ReadEnumerate(JsonElement element) =>
        new(ReadPath(element, "p"), (FileSystemLinkBehavior)element.GetInt32("lb"));

    public static void WriteStat(Utf8JsonWriter writer, FileSystemStatRequest request)
    {
        writer.WriteString("p", request.Path.Value);
        writer.WriteNumber("lb", (int)request.LinkBehavior);
    }

    public static FileSystemStatRequest ReadStat(JsonElement element) =>
        new(ReadPath(element, "p"), (FileSystemLinkBehavior)element.GetInt32("lb"));

    public static void WriteCreate(Utf8JsonWriter writer, FileSystemCreateRequest request)
    {
        writer.WriteString("p", request.Path.Value);
        writer.WriteNumber("k", (int)request.Kind);
        writer.WriteNumber("m", request.Permissions.Mode);
        if (request.ExpectedParentRevision is { } revision)
        {
            writer.WriteNumber("pr", revision);
        }

        if (request.SymbolicLinkTarget is { } target)
        {
            writer.WriteString("tg", target);
        }
    }

    public static FileSystemCreateRequest ReadCreate(JsonElement element) => new(
        ReadPath(element, "p"),
        (FileSystemEntryKind)element.GetInt32("k"),
        FileSystemPermissions.FromMode((ushort)element.GetInt32("m")),
        element.GetOptional("pr")?.GetInt64(),
        element.GetOptionalString("tg"));

    public static void WriteWrite(Utf8JsonWriter writer, FileSystemWriteRequest request, FileSystemContentDescriptor descriptor, byte[] content)
    {
        writer.WriteString("p", request.Path.Value);
        if (request.ExpectedRevision is { } revision)
        {
            writer.WriteNumber("er", revision);
        }

        WriteDescriptor(writer, "d", descriptor);
        writer.WriteBase64String("b", content);
    }

    public static (FileSystemWriteRequest Request, FileSystemContentDescriptor Descriptor, byte[] Content) ReadWrite(JsonElement element) => (
        new FileSystemWriteRequest(ReadPath(element, "p"), element.GetOptional("er")?.GetInt64()),
        ReadDescriptor(element.GetProperty("d")),
        element.GetProperty("b").GetBytesFromBase64());

    public static void WriteMove(Utf8JsonWriter writer, FileSystemMoveRequest request)
    {
        writer.WriteString("s", request.SourcePath.Value);
        writer.WriteString("d", request.DestinationPath.Value);
        writer.WriteNumber("er", request.ExpectedEntryRevision);
        writer.WriteNumber("sr", request.ExpectedSourceParentRevision);
        writer.WriteNumber("dr", request.ExpectedDestinationParentRevision);
    }

    public static FileSystemMoveRequest ReadMove(JsonElement element) => new(
        ReadPath(element, "s"), ReadPath(element, "d"),
        element.GetInt64("er"), element.GetInt64("sr"), element.GetInt64("dr"));

    public static void WriteCopy(Utf8JsonWriter writer, FileSystemCopyRequest request)
    {
        writer.WriteString("s", request.SourcePath.Value);
        writer.WriteString("d", request.DestinationPath.Value);
        writer.WriteNumber("er", request.ExpectedEntryRevision);
        writer.WriteNumber("dr", request.ExpectedDestinationParentRevision);
    }

    public static FileSystemCopyRequest ReadCopy(JsonElement element) => new(
        ReadPath(element, "s"), ReadPath(element, "d"), element.GetInt64("er"), element.GetInt64("dr"));

    public static void WriteDelete(Utf8JsonWriter writer, FileSystemDeleteRequest request)
    {
        writer.WriteString("p", request.Path.Value);
        writer.WriteNumber("er", request.ExpectedEntryRevision);
        writer.WriteNumber("pr", request.ExpectedParentRevision);
        writer.WriteBoolean("rc", request.Recursive);
    }

    public static FileSystemDeleteRequest ReadDelete(JsonElement element) => new(
        ReadPath(element, "p"), element.GetInt64("er"), element.GetInt64("pr"), element.GetFlag("rc"));

    public static void WriteSetPermissions(Utf8JsonWriter writer, FileSystemSetPermissionsRequest request)
    {
        writer.WriteString("p", request.Path.Value);
        writer.WriteNumber("m", request.Permissions.Mode);
        writer.WriteNumber("er", request.ExpectedRevision);
        writer.WriteNumber("lb", (int)request.LinkBehavior);
    }

    public static FileSystemSetPermissionsRequest ReadSetPermissions(JsonElement element) => new(
        ReadPath(element, "p"),
        FileSystemPermissions.FromMode((ushort)element.GetInt32("m")),
        element.GetInt64("er"),
        (FileSystemLinkBehavior)element.GetInt32("lb"));

    // ---- Network ------------------------------------------------------------------------------

    public static void WriteNetwork<T>(Utf8JsonWriter writer, KazoNetworkResult<T> result, Action<Utf8JsonWriter, T> writeValue)
    {
        writer.WriteNumber("ne", (int)result.Error);
        if (result.Message is { } message)
        {
            writer.WriteString("nm", message);
        }

        if (result.Succeeded && result.Value is { } value)
        {
            writeValue(writer, value);
        }
    }

    public static KazoNetworkResult<T> ReadNetwork<T>(JsonElement element, Func<JsonElement, T> readValue)
    {
        KazoNetworkError error = (KazoNetworkError)element.GetInt32("ne");
        return error == KazoNetworkError.None
            ? KazoNetworkResult<T>.Success(readValue(element))
            : KazoNetworkResult<T>.Failure(error, element.GetOptionalString("nm"));
    }

    public static void WriteHostEntry(Utf8JsonWriter writer, KazoHostEntry entry)
    {
        writer.WriteString("h", entry.HostName);
        WriteStrings(writer, "ad", entry.AddressList.Select(static address => address.ToString()));
        WriteStrings(writer, "al", entry.Aliases);
        writer.WriteNumber("so", (int)entry.Source);
        if (entry.SourceDetail is { } detail)
        {
            writer.WriteString("sd", detail);
        }
    }

    public static KazoHostEntry ReadHostEntry(JsonElement element) => new(
        element.GetString("h"),
        [.. ReadStrings(element, "ad").Select(IPAddress.Parse)],
        ReadStrings(element, "al"))
    {
        Source = element.TryGetProperty("so", out JsonElement source) ? (KazoDnsSource)source.GetInt32() : KazoDnsSource.Unknown,
        SourceDetail = element.GetOptionalString("sd")
    };

    // ---- Listening sockets (ADR 0074, section 2) ------------------------------------------------

    public static void WriteListenerExchange(Utf8JsonWriter writer, string name, KazoHttpListenerExchange exchange)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("x", exchange.Id);
        writer.WriteString("me", exchange.Method);
        writer.WriteString("u", exchange.Url.OriginalString);
        WritePairs(writer, "hd", exchange.Headers);
        if (exchange.ContentType is { } contentType)
        {
            writer.WriteString("ct", contentType);
        }

        writer.WriteBase64String("bd", exchange.Body);
        writer.WriteString("ra", exchange.RemoteEndPoint.ToString());
        writer.WriteString("la", exchange.LocalEndPoint.ToString());
        writer.WriteEndObject();
    }

    public static KazoHttpListenerExchange ReadListenerExchange(JsonElement element) => new(
        element.GetInt64("x"),
        element.GetString("me"),
        new Uri(element.GetString("u"), UriKind.Absolute),
        ReadPairs(element.GetProperty("hd")),
        element.GetOptionalString("ct"),
        element.GetProperty("bd").GetBytesFromBase64(),
        IPEndPoint.Parse(element.GetString("ra")),
        IPEndPoint.Parse(element.GetString("la")));

    public static void WriteListenerReply(Utf8JsonWriter writer, string name, KazoHttpListenerReply reply)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("sc", reply.StatusCode);
        if (reply.ReasonPhrase is { } reason)
        {
            writer.WriteString("rp", reason);
        }

        WritePairs(writer, "hd", reply.Headers);
        if (reply.ContentType is { } contentType)
        {
            writer.WriteString("ct", contentType);
        }

        writer.WriteBase64String("b", reply.Body);
        writer.WriteEndObject();
    }

    public static KazoHttpListenerReply ReadListenerReply(JsonElement element) => new(
        element.GetInt32("sc"),
        element.GetOptionalString("rp"),
        ReadPairs(element.GetProperty("hd")),
        element.GetOptionalString("ct"),
        element.GetProperty("b").GetBytesFromBase64());

    public static void WriteListeners(Utf8JsonWriter writer, IReadOnlyList<KazoTcpListenerInfo> listeners)
    {
        writer.WriteStartArray("ls");
        foreach (KazoTcpListenerInfo listener in listeners)
        {
            writer.WriteStartObject();
            writer.WriteString("ad", listener.Address.ToString());
            writer.WriteNumber("po", listener.Port);
            if (listener.ProcessId is { } pid)
            {
                writer.WriteNumber("p", pid);
            }

            if (listener.ProgramName is { } program)
            {
                writer.WriteString("pg", program);
            }

            if (listener.Owner is { } owner)
            {
                writer.WriteString("ow", owner);
            }

            WriteStrings(writer, "px", listener.Prefixes);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes the relay's state of one app (ADR 0278 §1).</summary>
    public static void WriteRelayState(Utf8JsonWriter writer, KazoRelayState state)
    {
        writer.WriteNumber("rs", (int)state.Status);
        WriteInts(writer, "tb", state.TcpBlockedPorts);
        WriteInts(writer, "ub", state.UdpBlockedPorts);
    }

    /// <summary>Reads what <see cref="WriteRelayState"/> wrote.</summary>
    public static KazoRelayState ReadRelayState(JsonElement element) =>
        new((KazoRelayStatus)element.GetInt32("rs"))
        {
            TcpBlockedPorts = ReadInts(element, "tb"),
            UdpBlockedPorts = ReadInts(element, "ub")
        };

    /// <summary>
    /// Writes what the OS needs to allow a direct request from a worker (ADR 0282 §4): method, URI,
    /// headers and the body's type and length. The body itself stays in the worker.
    /// </summary>
    public static void WriteDirectCheck(Utf8JsonWriter writer, KazoDirectHttpRequest request)
    {
        writer.WriteString("m", request.Method.Method);
        writer.WriteString("u", request.RequestUri.AbsoluteUri);
        WriteStrings(writer, "hk", request.Headers.Select(static header => header.Key));
        WriteStrings(writer, "hv", request.Headers.Select(static header => header.Value));
        if (request.Content is { } content)
        {
            writer.WriteString("ct", content.ContentType);
            if (content.Length is { } length)
            {
                writer.WriteNumber("cl", length);
            }
        }
    }

    /// <summary>
    /// Reads what <see cref="WriteDirectCheck"/> wrote, as a request whose body is empty but keeps
    /// its type and length (the OS only checks and counts it).
    /// </summary>
    public static KazoDirectHttpRequest ReadDirectCheck(JsonElement element)
    {
        KazoDirectHttpRequest request = new(
            new System.Net.Http.HttpMethod(element.GetString("m")), new Uri(element.GetString("u"), UriKind.Absolute));
        string[] keys = ReadStrings(element, "hk");
        string[] values = ReadStrings(element, "hv");
        for (int index = 0; index < Math.Min(keys.Length, values.Length); index++)
        {
            request.Headers.Add(new(keys[index], values[index]));
        }

        if (element.GetOptionalString("ct") is { } contentType)
        {
            long? length = element.TryGetProperty("cl", out JsonElement cl) ? cl.GetInt64() : null;
            request.Content = KazoDirectHttpContent.FromStream(Stream.Null, contentType, length);
        }

        return request;
    }

    private static void WriteInts(Utf8JsonWriter writer, string name, IReadOnlyList<int> values)
    {
        writer.WriteStartArray(name);
        foreach (int value in values)
        {
            writer.WriteNumberValue(value);
        }

        writer.WriteEndArray();
    }

    private static IReadOnlyList<int> ReadInts(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement array) ? [.. array.EnumerateArray().Select(static item => item.GetInt32())] : [];

    public static IReadOnlyList<KazoTcpListenerInfo> ReadListeners(JsonElement element) =>
    [
        .. element.GetProperty("ls").EnumerateArray().Select(static item => new KazoTcpListenerInfo(
            IPAddress.Parse(item.GetString("ad")),
            item.GetInt32("po"),
            item.GetOptional("p")?.GetInt64(),
            item.GetOptionalString("pg"),
            item.GetOptionalString("ow"),
            ReadStrings(item, "px")))
    ];

    public static void WritePingReply(Utf8JsonWriter writer, KazoPingReply reply)
    {
        if (reply.Address is { } address)
        {
            writer.WriteString("ad", address.ToString());
        }

        writer.WriteNumber("st", (int)reply.Status);
        writer.WriteNumber("rt", reply.RoundtripTime.Ticks);
        writer.WriteNumber("ttl", reply.Ttl);
    }

    public static KazoPingReply ReadPingReply(JsonElement element) => new(
        element.GetOptionalString("ad") is { } address ? IPAddress.Parse(address) : null,
        (KazoIPStatus)element.GetInt32("st"),
        TimeSpan.FromTicks(element.GetInt64("rt")),
        element.GetInt32("ttl"));

    private static void WriteCookies(Utf8JsonWriter writer, string name, IEnumerable<KazoCookie> cookies)
    {
        writer.WriteStartArray(name);
        foreach (KazoCookie cookie in cookies)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(cookie.Domain);
            writer.WriteStringValue(cookie.Name);
            writer.WriteStringValue(cookie.Value);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
    }

    private static KazoCookie[] ReadCookies(JsonElement element) =>
        [.. element.EnumerateArray().Select(static cookie => new KazoCookie(cookie[0].GetString()!, cookie[1].GetString()!, cookie[2].GetString()!))];

    public static void WriteHttpRequest(Utf8JsonWriter writer, KazoHttpRequest request)
    {
        writer.WriteString("me", request.Method);
        writer.WriteString("u", request.RequestUri.OriginalString);
        WritePairs(writer, "hd", request.Headers);
        if (request.Content is { } content)
        {
            // ADR 0074 section 1: the body crosses the worker boundary as its type and bytes.
            writer.WriteString("ct", content.ContentType);
            writer.WriteBase64String("bd", content.Bytes.Span);
        }

        WriteCookies(writer, "ck", request.Cookies);
    }

    public static KazoHttpRequest ReadHttpRequest(JsonElement element) => new(
        element.GetString("me"),
        new Uri(element.GetString("u"), UriKind.Absolute),
        ReadPairs(element.GetProperty("hd")),
        element.GetOptional("bd") is { } body
            ? new KazoHttpContent(body.GetBytesFromBase64(), element.GetString("ct"))
            : null,
        ReadCookies(element.GetProperty("ck")));

    /// <summary>
    /// Writes a response without its structured <see cref="KazoHttpResponse.Page"/>: only the browser
    /// window app renders it, and window apps never run in a worker (ADR 0070, section 1).
    /// </summary>
    public static void WriteHttpResponse(Utf8JsonWriter writer, KazoHttpResponse response)
    {
        writer.WriteNumber("sc", response.StatusCode);
        writer.WriteString("rp", response.ReasonPhrase);
        writer.WriteString("u", response.RequestUri.OriginalString);
        WritePairs(writer, "hd", response.Headers);
        writer.WriteBase64String("b", response.ContentBytes);
        writer.WriteNumber("rc", response.RedirectCount);
        WriteCookies(writer, "sk", response.SetCookies);
        writer.WriteNumber("src", (int)response.Source);
    }

    public static KazoHttpResponse ReadHttpResponse(JsonElement element) => new(
        element.GetInt32("sc"),
        element.GetString("rp"),
        new Uri(element.GetString("u"), UriKind.Absolute),
        ReadPairs(element.GetProperty("hd")),
        element.GetProperty("b").GetBytesFromBase64(),
        Page: null,
        element.GetInt32("rc"),
        ReadCookies(element.GetProperty("sk")))
    {
        Source = element.TryGetProperty("src", out JsonElement source) ? (KazoHttpResponseSource)source.GetInt32() : KazoHttpResponseSource.Simulated
    };

    public static void WritePortProbes(Utf8JsonWriter writer, IReadOnlyList<KazoPortProbeResult> probes)
    {
        writer.WriteStartArray("pp");
        foreach (KazoPortProbeResult probe in probes)
        {
            writer.WriteStartObject();
            writer.WriteNumber("po", probe.Port);
            writer.WriteNumber("st", (int)probe.State);
            if (probe.ServiceName is { } service)
            {
                writer.WriteString("sn", service);
            }

            if (probe.ServiceVersion is { } version)
            {
                writer.WriteString("sv", version);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<KazoPortProbeResult> ReadPortProbes(JsonElement element) =>
        [.. element.GetProperty("pp").EnumerateArray().Select(static probe => new KazoPortProbeResult(
            probe.GetInt32("po"), (KazoPortState)probe.GetInt32("st"), probe.GetOptionalString("sn"), probe.GetOptionalString("sv")))];

    public static void WriteFingerprint(Utf8JsonWriter writer, KazoOsFingerprint? fingerprint)
    {
        if (fingerprint is null)
        {
            return;
        }

        writer.WriteStartObject("os");
        writer.WriteString("n", fingerprint.Name);
        writer.WriteString("v", fingerprint.Version);
        writer.WriteNumber("a", fingerprint.Accuracy);
        writer.WriteEndObject();
    }

    public static KazoOsFingerprint? ReadFingerprint(JsonElement element) =>
        element.GetOptional("os") is { } os ? new KazoOsFingerprint(os.GetString("n"), os.GetString("v"), os.GetInt32("a")) : null;

    // ---- Apps, services, drives, intents ---------------------------------------------------------

    public static void WriteApps(Utf8JsonWriter writer, IReadOnlyList<KazoAppInfo> apps)
    {
        writer.WriteStartArray("apps");
        foreach (KazoAppInfo app in apps)
        {
            writer.WriteStartObject();
            writer.WriteString("id", app.Id);
            writer.WriteString("n", app.Name);
            writer.WriteString("d", app.Description);
            writer.WriteNumber("k", (int)app.Kind);
            writer.WriteString("c", app.Category);
            if (app.Icon is { } icon)
            {
                writer.WriteString("i", icon);
            }

            writer.WriteString("v", app.Version);
            writer.WriteString("pb", app.PublisherId);
            writer.WriteBoolean("sys", app.IsSystemApp);
            writer.WriteBoolean("hid", app.IsHidden);
            writer.WriteStartArray("fh");
            foreach (KazoAppFileHandler handler in app.FileHandlers)
            {
                writer.WriteStartObject();
                if (handler.MediaType is { } mediaType)
                {
                    writer.WriteString("mt", mediaType);
                }

                WriteStrings(writer, "ex", handler.Extensions);
                WriteStrings(writer, "ac", handler.Actions);
                WriteOptional(writer, "iu", handler.IconUrl);
                if (handler.Priority != 0)
                {
                    writer.WriteNumber("pr", handler.Priority);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteStrings(writer, "u", app.Urls);
            WriteStrings(writer, "cp", app.Capabilities);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<KazoAppInfo> ReadApps(JsonElement element) =>
        [.. element.GetProperty("apps").EnumerateArray().Select(static app => new KazoAppInfo(
            app.GetString("id"),
            app.GetString("n"),
            app.GetString("d"),
            (AppKind)app.GetInt32("k"),
            app.GetString("c"),
            app.GetOptionalString("i"),
            app.GetString("v"),
            app.GetString("pb"),
            app.GetFlag("sys"),
            app.GetFlag("hid"),
            [.. app.GetProperty("fh").EnumerateArray().Select(static handler => new KazoAppFileHandler(
                handler.GetOptionalString("mt"), ReadStrings(handler, "ex"), ReadStrings(handler, "ac"))
            {
                // ADR 0293: a file type's icon and priority, so a worker app sees them too.
                IconUrl = handler.GetOptionalString("iu"),
                Priority = handler.TryGetProperty("pr", out JsonElement priority) ? priority.GetInt32() : 0
            })])
        {
            Urls = app.TryGetProperty("u", out _) ? ReadStrings(app, "u") : [],
            Capabilities = app.TryGetProperty("cp", out _) ? ReadStrings(app, "cp") : []
        })];

    /// <summary>Writes the default handlers of <c>cat.defaults</c> (ADR 0121).</summary>
    public static void WriteAssociations(Utf8JsonWriter writer, IReadOnlyList<KazoFileAssociation> associations)
    {
        writer.WriteStartArray("fa");
        foreach (KazoFileAssociation association in associations)
        {
            writer.WriteStartObject();
            writer.WriteString("t", association.Target);
            writer.WriteString("a", association.Action);
            writer.WriteString("id", association.AppId);
            writer.WriteNumber("l", (int)association.Layer);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>Reads what <see cref="WriteAssociations"/> wrote.</summary>
    public static IReadOnlyList<KazoFileAssociation> ReadAssociations(JsonElement element) =>
        [.. element.GetProperty("fa").EnumerateArray().Select(static row => new KazoFileAssociation(
            row.GetString("t"), row.GetString("a"), row.GetString("id"), (KazoFileAssociationLayer)row.GetInt32("l")))];

    public static void WriteServiceResult(Utf8JsonWriter writer, ServiceControlResult result)
    {
        writer.WriteNumber("oc", (int)result.Outcome);
        if (result.ErrorCode is { } code)
        {
            writer.WriteString("ec", code);
        }
    }

    public static ServiceControlResult ReadServiceResult(JsonElement element) =>
        new((ServiceControlOutcome)element.GetInt32("oc"), element.GetOptionalString("ec"));

    /// <summary>Writes a service's state (ADR 0097) for <c>systemctl status</c> in a worker.</summary>
    public static void WriteServiceStatus(Utf8JsonWriter writer, ServiceStatusSnapshot status)
    {
        writer.WriteNumber("as", (int)status.ActiveState);
        writer.WriteNumber("rs", (int)status.Result);
        writer.WriteNumber("h", (int)status.Health);
        if (status.StatusText is { } text)
        {
            writer.WriteString("st", text);
        }

        if (status.StateChangedAtUtc is { } since)
        {
            writer.WriteNumber("ts", since.ToUnixTimeMilliseconds());
        }

        if (status.MainPid is { } pid)
        {
            writer.WriteNumber("pid", pid);
        }

        if (status.ExitCode is { } exitCode)
        {
            writer.WriteNumber("xc", exitCode);
        }
    }

    public static ServiceStatusSnapshot ReadServiceStatus(JsonElement element) => new(
        (ServiceActiveState)element.GetInt32("as"),
        (ServiceRunResult)element.GetInt32("rs"),
        (ServiceHealth)element.GetInt32("h"),
        element.GetOptionalString("st"),
        element.GetOptional("ts") is { } since ? DateTimeOffset.FromUnixTimeMilliseconds(since.GetInt64()) : null,
        element.GetOptional("pid") is { } pid ? pid.GetInt64() : null,
        element.GetOptional("xc") is { } exitCode ? exitCode.GetInt32() : null);

    /// <summary>Writes one <c>sd_notify</c>-like message of a service in a worker (ADR 0097, section 2).</summary>
    public static void WriteServiceNotification(Utf8JsonWriter writer, ServiceNotification notification)
    {
        writer.WriteBoolean("r", notification.Ready);
        if (notification.Health is { } health)
        {
            writer.WriteNumber("h", (int)health);
        }

        if (notification.StatusText is { } text)
        {
            writer.WriteString("st", text);
        }
    }

    public static ServiceNotification ReadServiceNotification(JsonElement element) => new(
        element.GetProperty("r").GetBoolean(),
        element.GetOptional("h") is { } health ? (ServiceHealth)health.GetInt32() : null,
        element.GetOptionalString("st"));

    public static void WriteDrives(Utf8JsonWriter writer, IReadOnlyList<KazoDriveSnapshot> drives)
    {
        writer.WriteStartArray("dr");
        foreach (KazoDriveSnapshot drive in drives)
        {
            writer.WriteStartObject();
            WriteDriveFields(writer, drive);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<KazoDriveSnapshot> ReadDrives(JsonElement element) =>
        [.. element.GetProperty("dr").EnumerateArray().Select(ReadDriveFields)];

    /// <summary>One drive, or none (<c>MountHostFolderAsync</c> when the user closed the dialog).</summary>
    public static void WriteDrive(Utf8JsonWriter writer, KazoDriveSnapshot? drive)
    {
        if (drive is not null)
        {
            writer.WriteStartObject("d");
            WriteDriveFields(writer, drive);
            writer.WriteEndObject();
        }
    }

    public static KazoDriveSnapshot? ReadDrive(JsonElement element) =>
        element.GetOptional("d") is { } drive ? ReadDriveFields(drive) : null;

    private static void WriteDriveFields(Utf8JsonWriter writer, KazoDriveSnapshot drive)
    {
        writer.WriteString("n", drive.Name);
        writer.WriteString("f", drive.DriveFormat);
        writer.WriteString("l", drive.VolumeLabel);
        writer.WriteNumber("t", drive.TotalSize);
        writer.WriteNumber("a", drive.AvailableFreeSpace);
        // ADR 0181: network drives, which are not ready until the browser grants its permission.
        writer.WriteNumber("ty", (int)drive.DriveType);
        writer.WriteBoolean("rd", drive.IsReady);
        // ADR 0270: the cloud account a drive belongs to.
        if (drive.Account is { } account)
        {
            writer.WriteString("ac", account);
        }

        if (drive.Root is { } root)
        {
            writer.WriteString("rt", root);
        }

        // ADR 0282 §3, §5: a drive kept while its provider is missing.
        if (drive.ProviderMissing != KazoDriveProviderMissingReason.None)
        {
            writer.WriteNumber("pm", (int)drive.ProviderMissing);
        }

        if (drive.ProviderFeatureId is { } feature)
        {
            writer.WriteString("pf", feature);
        }
    }

    private static KazoDriveSnapshot ReadDriveFields(JsonElement drive) =>
        new(drive.GetString("n"), drive.GetString("f"), drive.GetString("l"), drive.GetInt64("t"), drive.GetInt64("a"))
        {
            DriveType = drive.GetOptional("ty") is { } type ? (KazoDriveType)type.GetInt32() : KazoDriveType.Fixed,
            IsReady = drive.GetOptional("rd")?.GetBoolean() ?? true,
            Account = drive.GetOptionalString("ac"),
            Root = drive.GetOptionalString("rt"),
            ProviderMissing = drive.GetOptional("pm") is { } missing ? (KazoDriveProviderMissingReason)missing.GetInt32() : KazoDriveProviderMissingReason.None,
            ProviderFeatureId = drive.GetOptionalString("pf")
        };

    /// <summary>The descriptions of the network drive types (ADR 0282 §5); never a secret, only field names and labels.</summary>
    public static void WriteDriveTypeInfos(Utf8JsonWriter writer, IReadOnlyList<KazoNetworkDriveTypeInfo> types)
    {
        writer.WriteStartArray("dt");
        foreach (KazoNetworkDriveTypeInfo type in types)
        {
            writer.WriteStartObject();
            writer.WriteString("ty", type.Type);
            writer.WriteString("dn", type.DisplayName);
            writer.WriteNumber("cn", (int)type.Connection);
            WriteOptional(writer, "ic", type.Icon);
            WriteOptional(writer, "iu", type.IconUrl);
            WriteOptional(writer, "af", type.AppFolderPath);
            WriteOptional(writer, "fi", type.ProviderFeatureId);
            WriteOptional(writer, "fn", type.ProviderFeatureName);
            writer.WriteStartArray("sc");
            foreach (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccessScope scope in type.Scopes)
            {
                writer.WriteNumberValue((int)scope);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("fd");
            foreach (KazoNetworkDriveField field in type.Fields)
            {
                writer.WriteStartObject();
                writer.WriteString("n", field.Name);
                writer.WriteString("l", field.Label);
                writer.WriteNumber("k", (int)field.Kind);
                writer.WriteBoolean("r", field.Required);
                writer.WriteBoolean("sa", field.IsServerAddress);
                WriteOptional(writer, "d", field.Default);
                WriteOptional(writer, "p", field.Placeholder);
                writer.WriteStartArray("c");
                foreach (KazoNetworkDriveFieldChoice choice in field.Choices)
                {
                    writer.WriteStartObject();
                    writer.WriteString("v", choice.Value);
                    writer.WriteString("l", choice.Label);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<KazoNetworkDriveTypeInfo> ReadDriveTypeInfos(JsonElement element) =>
    [
        .. element.GetProperty("dt").EnumerateArray().Select(static type => new KazoNetworkDriveTypeInfo(
            type.GetString("ty"),
            type.GetString("dn"),
            (KazoNetworkDriveConnection)type.GetProperty("cn").GetInt32())
        {
            Icon = type.GetOptionalString("ic"),
            IconUrl = type.GetOptionalString("iu"),
            AppFolderPath = type.GetOptionalString("af"),
            ProviderFeatureId = type.GetOptionalString("fi"),
            ProviderFeatureName = type.GetOptionalString("fn"),
            Scopes = [.. type.GetProperty("sc").EnumerateArray().Select(static scope => (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccessScope)scope.GetInt32())],
            Fields =
            [
                .. type.GetProperty("fd").EnumerateArray().Select(static field => new KazoNetworkDriveField(
                    field.GetString("n"),
                    field.GetString("l"),
                    (KazoNetworkDriveFieldKind)field.GetProperty("k").GetInt32())
                {
                    Required = field.GetProperty("r").GetBoolean(),
                    IsServerAddress = field.TryGetProperty("sa", out JsonElement serverAddress) && serverAddress.GetBoolean(),
                    Default = field.GetOptionalString("d"),
                    Placeholder = field.GetOptionalString("p"),
                    Choices = [.. field.GetProperty("c").EnumerateArray().Select(static choice => new KazoNetworkDriveFieldChoice(choice.GetString("v"), choice.GetString("l")))]
                })
            ]
        })
    ];

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    /// <summary>A network drive request (ADR 0270); the secrets cross the channel once, to the OS.</summary>
    public static void WriteNetworkDriveRequest(Utf8JsonWriter writer, Kazo.Os.AppSdk.IO.KazoNetworkDriveRequest request)
    {
        writer.WriteString("ty", request.Type);
        if (request.Account is { } account)
        {
            writer.WriteString("ac", account);
        }

        if (request.Root is { } root)
        {
            writer.WriteString("rt", root);
        }

        WriteMap(writer, "op", request.Options);
        WriteMap(writer, "se", request.Secrets);
    }

    public static Kazo.Os.AppSdk.IO.KazoNetworkDriveRequest ReadNetworkDriveRequest(JsonElement element) =>
        new(element.GetString("ty"), element.GetOptionalString("ac"), element.GetOptionalString("rt"))
        {
            Options = ReadMap(element, "op"),
            Secrets = ReadMap(element, "se")
        };

    private static void WriteMap(Utf8JsonWriter writer, string name, IReadOnlyDictionary<string, string>? map)
    {
        if (map is null)
        {
            return;
        }

        writer.WriteStartObject(name);
        foreach ((string key, string value) in map)
        {
            writer.WriteString(key, value);
        }

        writer.WriteEndObject();
    }

    private static IReadOnlyDictionary<string, string>? ReadMap(JsonElement element, string name) =>
        element.GetOptional(name) is { } map
            ? map.EnumerateObject().ToDictionary(static property => property.Name, static property => property.Value.GetString() ?? string.Empty, StringComparer.Ordinal)
            : null;

    public static void WriteCloudAccount(Utf8JsonWriter writer, Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccount account)
    {
        writer.WriteString("id", account.Id);
        writer.WriteString("pv", account.ProviderId);
        writer.WriteNumber("sc", (int)account.Scope);
        writer.WriteString("dn", account.DisplayName);
        writer.WriteNumber("st", (int)account.State);
        writer.WriteString("at", account.ConnectedAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
    }

    public static Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccount ReadCloudAccount(JsonElement element) =>
        new(
            element.GetString("id"),
            element.GetString("pv"),
            (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccessScope)element.GetInt32("sc"),
            element.GetString("dn"),
            (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccountState)element.GetInt32("st"),
            DateTimeOffset.Parse(element.GetString("at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));

    public static void WriteCloudAccounts(Utf8JsonWriter writer, IReadOnlyList<Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccount> accounts)
    {
        writer.WriteStartArray("ca");
        foreach (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccount account in accounts)
        {
            writer.WriteStartObject();
            WriteCloudAccount(writer, account);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccount> ReadCloudAccounts(JsonElement element) =>
        [.. element.GetProperty("ca").EnumerateArray().Select(ReadCloudAccount)];

    public static void WriteCloudProviders(Utf8JsonWriter writer, IReadOnlyList<Kazo.Os.AppSdk.CloudAccounts.KazoCloudProvider> providers)
    {
        writer.WriteStartArray("cp");
        foreach (Kazo.Os.AppSdk.CloudAccounts.KazoCloudProvider provider in providers)
        {
            writer.WriteStartObject();
            writer.WriteString("id", provider.Id);
            writer.WriteString("dn", provider.DisplayName);
            writer.WriteStartArray("sc");
            foreach (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccessScope scope in provider.Scopes)
            {
                writer.WriteNumberValue((int)scope);
            }

            writer.WriteEndArray();
            if (provider.AppFolderPath is { } appFolder)
            {
                writer.WriteString("af", appFolder);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<Kazo.Os.AppSdk.CloudAccounts.KazoCloudProvider> ReadCloudProviders(JsonElement element) =>
    [
        .. element.GetProperty("cp").EnumerateArray().Select(static provider => new Kazo.Os.AppSdk.CloudAccounts.KazoCloudProvider(
            provider.GetString("id"),
            provider.GetString("dn"),
            [.. provider.GetProperty("sc").EnumerateArray().Select(static scope => (Kazo.Os.AppSdk.CloudAccounts.KazoCloudAccessScope)scope.GetInt32())])
        {
            AppFolderPath = provider.GetOptionalString("af")
        })
    ];

    public static void WriteCrossOriginIsolation(Utf8JsonWriter writer, KazoCrossOriginIsolationStatus status)
    {
        writer.WriteBoolean("i", status.IsIsolated);
        writer.WriteNumber("r", (int)status.Reason);
        writer.WriteNumber("s", (int)status.Setting);
        if (status.EmbedderPolicy is not null)
        {
            writer.WriteString("e", status.EmbedderPolicy);
        }

        writer.WriteBoolean("sp", status.SharedPipes);
        writer.WriteBoolean("sc", status.SynchronousWorkerCalls);
        writer.WriteBoolean("mm", status.BrowserMemoryMeasurement);
        writer.WriteNumber("tr", status.TimerResolution.Ticks);
    }

    public static KazoCrossOriginIsolationStatus ReadCrossOriginIsolation(JsonElement element) => new(
        element.GetProperty("i").GetBoolean(),
        (KazoCrossOriginIsolationReason)element.GetInt32("r"),
        (KazoCrossOriginIsolationSetting)element.GetInt32("s"),
        element.GetOptionalString("e"),
        element.GetProperty("sp").GetBoolean(),
        element.GetProperty("sc").GetBoolean(),
        element.GetProperty("mm").GetBoolean(),
        TimeSpan.FromTicks(element.GetInt64("tr")));

    public static void WriteLaunchResult(Utf8JsonWriter writer, AppIntentLaunchResult result)
    {
        writer.WriteNumber("oc", (int)result.Outcome);
        if (result.ErrorCode is { } code)
        {
            writer.WriteString("ec", code);
        }
    }

    public static AppIntentLaunchResult ReadLaunchResult(JsonElement element) =>
        new((AppIntentLaunchOutcome)element.GetInt32("oc"), element.GetOptionalString("ec"));

    public static void WriteOpenFileResult(Utf8JsonWriter writer, AppIntentOpenFileResult result)
    {
        writer.WriteNumber("oc", (int)result.Outcome);
        if (result.CandidateAppIds is { } candidates)
        {
            WriteStrings(writer, "ca", candidates);
        }

        if (result.ErrorCode is { } code)
        {
            writer.WriteString("ec", code);
        }

        if (result.FellBackToOpen)
        {
            writer.WriteBoolean("fb", true);
        }

        // ADR 0257 §3, §4: the catalog apps that open the file, as [id, name, catalog, icon, {lang: text}].
        if (result.SuggestedCatalogApps.Count > 0)
        {
            writer.WriteStartArray("sg");
            foreach (AppIntentSuggestedCatalogApp app in result.SuggestedCatalogApps)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(app.AppId);
                writer.WriteStringValue(app.Name);
                writer.WriteStringValue(app.Catalog);
                if (app.IconUri is { } icon)
                {
                    writer.WriteStringValue(icon);
                }
                else
                {
                    writer.WriteNullValue();
                }

                writer.WriteStartObject();
                foreach ((string language, string text) in app.ShortDescriptions)
                {
                    writer.WriteString(language, text);
                }

                writer.WriteEndObject();
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        }
    }

    public static AppIntentOpenFileResult ReadOpenFileResult(JsonElement element) => new(
        (AppIntentOpenFileOutcome)element.GetInt32("oc"),
        element.TryGetProperty("ca", out _) ? ReadStrings(element, "ca") : null,
        element.GetOptionalString("ec"),
        element.TryGetProperty("fb", out _) && element.GetFlag("fb"))
    {
        SuggestedCatalogApps = element.TryGetProperty("sg", out JsonElement suggested) && suggested.ValueKind == JsonValueKind.Array
            ? [.. suggested.EnumerateArray()
                .Where(static item => item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 3)
                .Select(ReadSuggestedCatalogApp)]
            : [],
    };

    /// <summary>One proposed catalog app; the icon and the descriptions are optional (an older OS sends three items).</summary>
    private static AppIntentSuggestedCatalogApp ReadSuggestedCatalogApp(JsonElement item)
    {
        Dictionary<string, string> descriptions = new(StringComparer.OrdinalIgnoreCase);
        if (item.GetArrayLength() > 4 && item[4].ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in item[4].EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    descriptions[property.Name] = property.Value.GetString()!;
                }
            }
        }

        return new AppIntentSuggestedCatalogApp(
            item[0].GetString() ?? string.Empty, item[1].GetString() ?? string.Empty, item[2].GetString() ?? string.Empty)
        {
            IconUri = item.GetArrayLength() > 3 && item[3].ValueKind == JsonValueKind.String ? item[3].GetString() : null,
            ShortDescriptions = descriptions,
        };
    }

    public static void WriteIntentResult(Utf8JsonWriter writer, AppIntentResult result)
    {
        writer.WriteNumber("oc", (int)result.Outcome);
        if (result.CandidateAppIds is { } candidates)
        {
            WriteStrings(writer, "ca", candidates);
        }

        if (result.ErrorCode is { } code)
        {
            writer.WriteString("ec", code);
        }
    }

    public static AppIntentResult ReadIntentResult(JsonElement element) => new(
        (AppIntentOutcome)element.GetInt32("oc"),
        element.TryGetProperty("ca", out _) ? ReadStrings(element, "ca") : null,
        element.GetOptionalString("ec"));

    /// <summary>Writes the program a process was launched to run (ADR 0289 §4) as the object <paramref name="name"/>.</summary>
    public static void WriteProgramLaunch(Utf8JsonWriter writer, string name, Kazo.Os.AppSdk.Programs.ProgramLaunch program)
    {
        writer.WriteStartObject(name);
        writer.WriteString("p", program.Path);
        if (program.MediaType is { } mediaType)
        {
            writer.WriteString("mt", mediaType);
        }

        writer.WriteNumber("d", (int)program.Detail);
        WriteStrings(writer, "a", program.Arguments);
        writer.WriteEndObject();
    }

    /// <summary>Reads what <see cref="WriteProgramLaunch"/> wrote.</summary>
    public static Kazo.Os.AppSdk.Programs.ProgramLaunch ReadProgramLaunch(JsonElement element) => new(
        element.GetString("p"),
        element.GetOptionalString("mt"),
        (Kazo.Os.AppSdk.Programs.ProgramDetail)element.GetInt32("d"),
        ReadStrings(element, "a"));

    /// <summary>Writes one intent delivered to a process (ADR 0096, section 5) as the object <paramref name="name"/>.</summary>
    public static void WriteIntentDelivery(Utf8JsonWriter writer, string name, AppIntentDelivery delivery)
    {
        writer.WriteStartObject(name);
        writer.WriteString("id", delivery.IntentId);
        if (delivery.PayloadJson is { } payload)
        {
            writer.WriteString("pl", payload);
        }

        if (delivery.SenderAppId is { } sender)
        {
            writer.WriteString("snd", sender);
        }

        if (delivery.Sender is { } marked)
        {
            WriteIntentSender(writer, "sd", marked);
        }

        WriteStrings(writer, "ar", delivery.Arguments);
        writer.WriteEndObject();
    }

    public static AppIntentDelivery ReadIntentDelivery(JsonElement element) =>
        new(element.GetString("id"), element.GetOptionalString("pl"), element.GetOptionalString("snd"))
        {
            Arguments = ReadStrings(element, "ar"),
            Sender = element.GetOptional("sd") is { } sender ? ReadIntentSender(sender) : null
        };

    /// <summary>Writes the sender the OS marked on a launch or an intent (ADR 0253) as the object <paramref name="name"/>.</summary>
    public static void WriteIntentSender(Utf8JsonWriter writer, string name, KazoIntentSender sender)
    {
        writer.WriteStartObject(name);
        writer.WriteString("a", sender.AppId);
        writer.WriteString("u", sender.UserId);
        writer.WriteNumber("k", (int)sender.Kind);
        writer.WriteEndObject();
    }

    public static KazoIntentSender ReadIntentSender(JsonElement element)
    {
        // A kind this OS does not know (a corrupt message) reads as the OS itself, never as another kind.
        KazoIntentSenderKind kind = (KazoIntentSenderKind)element.GetInt32("k");
        return new(
            element.GetString("a"),
            element.GetString("u"),
            Enum.IsDefined(kind) ? kind : KazoIntentSenderKind.System);
    }

    public static void WriteClipboardFiles(Utf8JsonWriter writer, KazoClipboardFileList? files)
    {
        if (files is null)
        {
            return;
        }

        writer.WriteStartObject("cf");
        writer.WriteNumber("op", (int)files.Operation);
        WriteStrings(writer, "ps", files.Paths);
        writer.WriteEndObject();
    }

    public static KazoClipboardFileList? ReadClipboardFiles(JsonElement element) =>
        element.GetOptional("cf") is { } files
            ? new KazoClipboardFileList((KazoClipboardFileOperation)files.GetInt32("op"), ReadStrings(files, "ps"))
            : null;

    // ---- Processes ------------------------------------------------------------------------------

    public static void WriteProcess(Utf8JsonWriter writer, string name, ProcessRecord process)
    {
        writer.WritePropertyName(name);
        WriteProcessValue(writer, process);
    }

    /// <summary>The process table, for the synchronous <c>ListProcesses</c> of a worker (ADR 0131, section 4).</summary>
    public static void WriteProcesses(Utf8JsonWriter writer, string name, IReadOnlyList<ProcessRecord> processes)
    {
        writer.WriteStartArray(name);
        foreach (ProcessRecord process in processes)
        {
            WriteProcessValue(writer, process);
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<ProcessRecord> ReadProcesses(JsonElement element, string name) =>
        [.. element.GetProperty(name).EnumerateArray().Select(ReadProcess)];

    private static void WriteProcessValue(Utf8JsonWriter writer, ProcessRecord process)
    {
        writer.WriteStartObject();
        writer.WriteNumber("pid", process.Pid.Value);
        if (process.ParentPid is { } parent)
        {
            writer.WriteNumber("pp", parent.Value);
        }

        writer.WriteString("app", process.AppId);
        writer.WriteString("in", process.AppInstanceId.Value.ToString("N"));
        writer.WriteNumber("k", (int)process.Kind);
        writer.WriteString("u", process.UserId.Value.ToString("N"));
        writer.WriteString("s", process.SessionId.Value.ToString("N"));
        writer.WriteNumber("st", (int)process.State);
        ResourceProfile profile = process.ResourceProfile;
        writer.WriteStartArray("rp");
        foreach (double weight in new[]
                 {
                     profile.BaselineCpuWeight, profile.BurstCpuWeight, profile.BaselineMemoryWeight, profile.BurstMemoryWeight,
                     profile.BaselineStorageIoWeight, profile.BurstStorageIoWeight, profile.BaselineNetworkIoWeight, profile.BurstNetworkIoWeight
                 })
        {
            writer.WriteNumberValue(weight);
        }

        writer.WriteEndArray();
        if (process.ServiceHealth is { } health)
        {
            writer.WriteNumber("h", (int)health);
        }

        WriteTime(writer, "cr", process.CreatedAtUtc);
        if (process.StartedAtUtc is { } started)
        {
            WriteTime(writer, "sa", started);
        }

        if (process.StoppedAtUtc is { } stopped)
        {
            WriteTime(writer, "so", stopped);
        }

        if (process.ExitCode is { } code)
        {
            writer.WriteNumber("ec", code);
        }

        if (process.ExitReason is { } reason)
        {
            writer.WriteNumber("er", (int)reason);
        }

        writer.WriteEndObject();
    }

    public static ProcessRecord ReadProcess(JsonElement element)
    {
        double[] weights = [.. element.GetProperty("rp").EnumerateArray().Select(static weight => weight.GetDouble())];
        return new ProcessRecord(
            ProcessId.FromInt64(element.GetInt64("pid")),
            element.GetOptional("pp") is { } parent ? ProcessId.FromInt64(parent.GetInt64()) : null,
            element.GetString("app"),
            AppInstanceId.FromGuid(Guid.ParseExact(element.GetString("in"), "N")),
            (AppKind)element.GetInt32("k"),
            LocalUserId.FromGuid(Guid.ParseExact(element.GetString("u"), "N")),
            SessionId.FromGuid(Guid.ParseExact(element.GetString("s"), "N")),
            (ProcessState)element.GetInt32("st"),
            new ResourceProfile(weights[0], weights[1], weights[2], weights[3], weights[4], weights[5], weights[6], weights[7]),
            element.GetOptional("h") is { } health ? (ServiceHealth)health.GetInt32() : null,
            ReadTime(element, "cr"),
            element.TryGetProperty("sa", out _) ? ReadTime(element, "sa") : null,
            element.TryGetProperty("so", out _) ? ReadTime(element, "so") : null,
            element.GetOptional("ec")?.GetInt32(),
            element.GetOptional("er") is { } reason ? (ProcessExitReason)reason.GetInt32() : null);
    }

    // ---- User events (ADR 0254) ---------------------------------------------------------------

    public static void WriteUserEvent(Utf8JsonWriter writer, Kazo.Os.AppSdk.UserEvents.KazoUserEvent userEvent)
    {
        writer.WriteString("k", userEvent.Kind);
        writer.WriteString("m", userEvent.Message);
        writer.WriteNumber("s", (int)userEvent.Severity);
        WriteEventSubject(writer, userEvent.Subject);
        if (userEvent.Properties is not null)
        {
            WriteDictionary(writer, "pr", userEvent.Properties);
        }
    }

    public static Kazo.Os.AppSdk.UserEvents.KazoUserEvent ReadUserEvent(JsonElement element) => new(
        element.GetString("k"),
        element.GetString("m"),
        ReadEventSubject(element),
        (Kazo.Os.AppSdk.UserEvents.KazoEventSeverity)element.GetInt32("s"),
        element.TryGetProperty("pr", out _) ? ReadDictionary(element, "pr") : null);

    public static void WriteUserEventFilter(Utf8JsonWriter writer, Kazo.Os.AppSdk.UserEvents.KazoUserEventFilter filter)
    {
        WriteOptionalString(writer, "k", filter.Kind);
        WriteOptionalString(writer, "st", filter.SubjectType);
        WriteOptionalString(writer, "si", filter.SubjectId);
        WriteOptionalString(writer, "q", filter.Search);
        if (filter.MinimumSeverity is { } severity)
        {
            writer.WriteNumber("ms", (int)severity);
        }

        if (filter.Since is { } since)
        {
            WriteTime(writer, "sn", since);
        }

        writer.WriteNumber("l", filter.Limit);
    }

    public static Kazo.Os.AppSdk.UserEvents.KazoUserEventFilter ReadUserEventFilter(JsonElement element) => new()
    {
        Kind = element.GetOptionalString("k"),
        SubjectType = element.GetOptionalString("st"),
        SubjectId = element.GetOptionalString("si"),
        Search = element.GetOptionalString("q"),
        MinimumSeverity = element.GetOptional("ms") is { } severity ? (Kazo.Os.AppSdk.UserEvents.KazoEventSeverity)severity.GetInt32() : null,
        Since = element.TryGetProperty("sn", out _) ? ReadTime(element, "sn") : null,
        Limit = element.GetInt32("l"),
    };

    public static void WriteUserEventEntries(Utf8JsonWriter writer, IReadOnlyList<Kazo.Os.AppSdk.UserEvents.KazoUserEventEntry> entries)
    {
        writer.WriteStartArray("ev");
        foreach (Kazo.Os.AppSdk.UserEvents.KazoUserEventEntry entry in entries)
        {
            writer.WriteStartObject();
            WriteTime(writer, "t", entry.TimestampUtc);
            writer.WriteString("a", entry.AppId);
            if (entry.ProcessId is { } pid)
            {
                writer.WriteNumber("p", pid);
            }

            writer.WriteString("k", entry.Kind);
            writer.WriteString("m", entry.Message);
            writer.WriteNumber("s", (int)entry.Severity);
            WriteEventSubject(writer, entry.Subject);
            WriteDictionary(writer, "pr", entry.Properties);
            WriteOptionalString(writer, "snd", entry.SenderAppId);
            // ADR 0291 (345 A): how the sender asked, read back like in-process.
            WriteOptionalString(writer, "sk", entry.SenderKind);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static IReadOnlyList<Kazo.Os.AppSdk.UserEvents.KazoUserEventEntry> ReadUserEventEntries(JsonElement element) =>
        [.. element.GetProperty("ev").EnumerateArray().Select(static item => new Kazo.Os.AppSdk.UserEvents.KazoUserEventEntry(
            ReadTime(item, "t"),
            item.GetString("a"),
            item.GetOptional("p")?.GetInt64(),
            item.GetString("k"),
            item.GetString("m"),
            ReadEventSubject(item),
            (Kazo.Os.AppSdk.UserEvents.KazoEventSeverity)item.GetInt32("s"),
            ReadDictionary(item, "pr"),
            item.GetOptionalString("snd"))
        {
            SenderKind = item.GetOptionalString("sk"),
        })];

    private static void WriteEventSubject(Utf8JsonWriter writer, Kazo.Os.AppSdk.UserEvents.KazoEventSubject? subject)
    {
        if (subject is null)
        {
            return;
        }

        writer.WriteStartObject("sj");
        writer.WriteString("t", subject.Type);
        writer.WriteString("i", subject.Id);
        writer.WriteString("n", subject.DisplayName);
        writer.WriteEndObject();
    }

    private static Kazo.Os.AppSdk.UserEvents.KazoEventSubject? ReadEventSubject(JsonElement element) =>
        element.GetOptional("sj") is { } subject
            ? new Kazo.Os.AppSdk.UserEvents.KazoEventSubject(subject.GetString("t"), subject.GetString("i"), subject.GetString("n"))
            : null;

    private static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }
}
