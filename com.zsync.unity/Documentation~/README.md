# Zsync for Unity

[English](README.md) | [中文](README.zh-CN.md)

`com.zsync.unity` is a small HTTP zsync client for Unity. It downloads only the byte
ranges that are missing from a local seed file and reconstructs the complete new file,
verifying every downloaded block and the final whole-file hash.

It works in the Editor, desktop/mobile players, and WebGL builds. WeChat mini games use
the `WXFileSystemManager` API automatically.

## Quick start

```csharp
using ZsyncUnity;
using UnityEngine;

public sealed class UpdateExample : MonoBehaviour
{
    private async void Start()
    {
        var result = await Zsync.zsync(
            "/persistent/data/config.bin",                  // existing local seed
            "https://cdn.example.com/data/config.bin",      // new file URL
            "/persistent/data/config.bin.next");            // output file

        if (result.WasAlreadyUpToDate)
        {
            Debug.Log("Already up to date.");
            return;
        }

        Debug.Log($"Downloaded {result.BytesDownloaded} bytes, " +
                  $"reused {result.BytesReused} of {result.TotalBytes} bytes.");
    }
}
```

`localFile` is only used as a seed. It is never modified. The reconstructed file is written
to `newFile` through a temporary file and renamed into place only after final hash
verification. A common update flow is:

1. Update from `app.bin` into `app.bin.next`.
2. Replace the old file with `app.bin.next` after the task succeeds.
3. Keep the new file as the seed for the next update.

If `localFile == newFile` and the file already matches the control file, the call returns
without rewriting it (`WasAlreadyUpToDate == true`). Otherwise `newFile` is replaced
atomically by rename on supported platforms.

## Generating the control file

Generate the `.zsync` control file next to the target file with the standard `zsyncmake`:

```bash
zsyncmake -u https://cdn.example.com/path/data.bin \
          -o data.bin.zsync \
          data.bin
```

Upload **both** files:

- `https://cdn.example.com/path/data.bin`
- `https://cdn.example.com/path/data.bin.zsync`

With the default call above, `remoteUrl` points at the data file and the client fetches
`remoteUrl + ".zsync"`, preserving any query string. You can also pass the control file URL
directly:

```csharp
await Zsync.zsync(localSeed, "https://cdn.example.com/path/data.bin.zsync", newFile);
```

In that form the data URL comes from the control file's `URL:` header, so pass an absolute
`-u` URL when generating it.

## CDN and server requirements

- **HTTP Range**: the data file must be served with byte-range support (`Accept-Ranges:
  bytes`, `206 Partial Content`).
- **Do not gzip the data file or its Range responses.** Range offsets must refer to the
  bytes that are actually transferred. Native players send `Accept-Encoding: identity`;
  browsers do not allow that header, so configure the CDN not to compress `.bin`/patch
  payloads.
- **CORS for WebGL**: allow the game's origin and the `Range` request header, for example
  `Access-Control-Allow-Headers: Range`, and expose `Content-Range`,
  `Content-Length`, and `Content-Encoding`.
- The control file itself may be cached/compressed normally.
- If a server ignores `Range` and returns `200`, the client can, by default, verify and
  accept the full response as a fallback. Set `AllowFullDownloadFallback = false` to make
  that an error instead.

## API

```csharp
Task<ZsyncResult> Zsync.zsync(
    string localFile,
    string remoteUrl,
    string newFile,
    ZsyncOptions options = null);
```

Call it from the Unity main thread. The returned task completes on the Unity main thread,
with the result or an exception. Use `await` or inspect `task.Exception`; failures include
HTTP, protocol, hash, and I/O errors.

### ZsyncResult

| Field | Meaning |
| --- | --- |
| `TotalBytes` / `TotalBlocks` | Size and block count of the target file |
| `BytesReused` | Bytes copied from `localFile` |
| `ControlBytesDownloaded` | Size of the `.zsync` control file |
| `DataBytesDownloaded` | Bytes of the target file transferred |
| `BytesDownloaded` | `ControlBytesDownloaded + DataBytesDownloaded` |
| `ReusedBlocks` / `DownloadedBlocks` | Per-block reuse/download counts |
| `HttpRequestCount` | Number of HTTP requests made |
| `WasAlreadyUpToDate` | The seed already equaled the target; nothing was written |
| `UsedFullDownloadFallback` | The server returned `200` and the whole target was downloaded |
| `FileHashAlgorithm` / `FileHash` | Whole-file hash algorithm and expected hex digest |
| `LocalFile` / `NewFile` / `RemoteUrl` / `ControlUrl` / `DataUrl` | Resolved paths and URLs |

### ZsyncOptions

| Option | Default | Meaning |
| --- | --- | --- |
| `MaxRangeBytes` | 4 MiB | Maximum bytes requested by one Range request |
| `MaxGapMergeBytes` | 16 KiB | Merge missing runs across small reusable gaps to avoid tiny requests. Extra downloaded blocks are still MD4-verified |
| `AllowFullDownloadFallback` | `true` | Accept and verify an HTTP 200 full response when Range is unsupported |
| `RetryCount` | 2 | Retries for transient failures |
| `RetryDelayMilliseconds` | 500 | Initial retry delay; doubles after each attempt |
| `TimeoutSeconds` | 30 | Per-request timeout (`0` uses Unity's default) |
| `Headers` | empty | Extra request headers, e.g. CDN authorization |
| `Progress` | `null` | Callback invoked on the Unity main thread |
| `CancellationToken` | `None` | Cancels pending work |

```csharp
var options = new ZsyncOptions
{
    MaxRangeBytes = 2 * 1024 * 1024,
    Headers = { ["Authorization"] = "Bearer ..." },
    Progress = progress =>
        Debug.Log($"{progress.Phase} {progress.Fraction:P0}"),
    CancellationToken = cancellationToken
};

var result = await Zsync.zsync(localFile, remoteUrl, newFile, options);
```

`ZsyncProgress` reports `Phase`, `CompletedBlocks`, `TotalBlocks`, `TotalBytes`,
`BytesReused`, `DataBytesDownloaded`, and `ControlBytesDownloaded`. `Fraction` is the
completed-block ratio, not the downloaded-byte ratio, because reused blocks cost no
bandwidth.

## Minimizing download size

- Keep the newest possible local seed file. The closer the seed is to the target, the
  fewer blocks must be downloaded.
- Set `MaxGapMergeBytes = 0` to download only exact missing runs. This minimizes bytes but
  can increase the number of HTTP requests.
- `MaxRangeBytes` changes request splitting and request count, not the amount of data that
  must be downloaded. Use it to trade memory/request behavior.
- Disable gzip for the data file on the CDN and make sure Range is supported. Compressed
  responses break byte offsets and cause verification failures.
- The control file is downloaded in full, but it is normally small; almost all traffic
  comes from missing data blocks.

## Storage paths and WebGL

- Desktop and mobile use normal filesystem paths.
- On WebGL, paths are relative to Unity's Emscripten filesystem or can be absolute
  virtual paths.
- On WeChat mini games, paths are resolved under `WX.env.USER_DATA_PATH`. Files outside
  that user directory are not persistent, so keep both `localFile` and `newFile` inside it
  (for example `"data/app.bin"`). The package opens, truncates, reads, writes, renames, and
  deletes files through `WXFileSystemManager`.
- WebGL requests use `UnityWebRequest`'s XHR backend. Custom `Headers` must be allowed by
  the server's CORS policy.

## Notes

- The client implements rolling-checksum block matching, MD4 per-block verification, and
  SHA-256 (or legacy SHA-1) whole-file verification.
- HTTP requests are sequential. This keeps memory use bounded and plays well with CDNs;
  Range requests are coalesced into at most `MaxRangeBytes` chunks.
- `MaxGapMergeBytes` reduces request overhead when a few reusable blocks sit between
  modified regions. It never trusts those extra bytes: each block is checked before it is
  written.
- The runtime assembly references the WeChat WebGL SDK assembly (`Wx`) for its
  `UNITY_WEBGL && !UNITY_EDITOR` storage path, so it compiles in every build target of this
  project. In a project without that SDK, remove the `Wx` entry from
  `Runtime/ZsyncUnity.asmdef` (and delete `Runtime/ZsyncWebGLStorage.cs`) when you do not
  target WeChat mini games.
