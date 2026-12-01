# Unity Zsync 增量更新

[English](README.md)

`com.zsync.unity` 是一个面向 Unity 的轻量 HTTP zsync 客户端。它只下载本地种子文件中缺失的字节范围，并在本地重建完整的新文件；每个下载块和最终整文件哈希都会校验。

支持 Editor、桌面/移动端 Player 和 WebGL 构建。微信小游戏会自动使用 `WXFileSystemManager` 读写持久化目录。

## 快速开始

```csharp
using ZsyncUnity;
using UnityEngine;

public sealed class UpdateExample : MonoBehaviour
{
    private async void Start()
    {
        var result = await Zsync.zsync(
            "/persistent/data/config.bin",                  // 本地旧文件（种子）
            "https://cdn.example.com/data/config.bin",      // 新文件地址
            "/persistent/data/config.bin.next");            // 输出文件

        if (result.WasAlreadyUpToDate)
        {
            Debug.Log("已经是最新版本。");
            return;
        }

        Debug.Log($"下载了 {result.BytesDownloaded} 字节，" +
                  $"复用了 {result.BytesReused} / {result.TotalBytes} 字节。");
    }
}
```

`localFile` 只作为种子使用，不会被修改。重建结果先写入临时文件，最终哈希校验通过后才重命名到 `newFile`。推荐的更新流程：

1. 从 `app.bin` 更新到 `app.bin.next`。
2. 更新成功后用 `app.bin.next` 替换旧文件。
3. 把新文件保留为下一次更新的种子。

如果 `localFile == newFile` 且文件已经与控制文件完全匹配，调用会直接返回，不重写文件（`WasAlreadyUpToDate == true`）。否则在支持平台上，`newFile` 会通过重命名方式替换。

## 生成控制文件

使用标准 `zsyncmake` 在目标文件旁生成 `.zsync` 控制文件：

```bash
zsyncmake -u https://cdn.example.com/path/data.bin \
          -o data.bin.zsync \
          data.bin
```

需要同时上传两个文件：

- `https://cdn.example.com/path/data.bin`
- `https://cdn.example.com/path/data.bin.zsync`

按上面的调用方式，`remoteUrl` 指向数据文件，客户端会自动请求 `remoteUrl + ".zsync"`，并保留 URL 中的 query 参数。也可以直接传入控制文件地址：

```csharp
await Zsync.zsync(localSeed, "https://cdn.example.com/path/data.bin.zsync", newFile);
```

这种方式下，数据地址来自控制文件的 `URL:` 头，因此生成控制文件时 `-u` 必须使用可访问的绝对 URL。

## CDN 与服务器要求

- **HTTP Range**：数据文件必须支持字节范围请求（返回 `Accept-Ranges: bytes` 和 `206 Partial Content`）。
- **不要对数据文件及其 Range 响应启用 gzip**。Range 偏移必须对应实际传输的原始字节。原生平台会发送 `Accept-Encoding: identity`，但浏览器不允许设置该请求头，因此需要在 CDN 上配置 `.bin`/补丁文件不压缩。
- **WebGL 的 CORS**：允许游戏所在域名，并允许 `Range` 请求头，例如 `Access-Control-Allow-Headers: Range`；同时暴露 `Content-Range`、`Content-Length` 和 `Content-Encoding` 响应头。
- 控制文件本身可以正常缓存或压缩。
- 如果服务器忽略 `Range` 并返回 `200`，客户端默认会校验并接受完整响应作为回退。可以设置 `AllowFullDownloadFallback = false` 让这种情况直接报错。

## API

```csharp
Task<ZsyncResult> Zsync.zsync(
    string localFile,
    string remoteUrl,
    string newFile,
    ZsyncOptions options = null);
```

请从 Unity 主线程调用。返回的 Task 会在 Unity 主线程完成，结果为 `ZsyncResult` 或抛出异常。可以使用 `await`，也可以检查 `task.Exception`；异常包括 HTTP、协议、哈希和 I/O 错误。

### ZsyncResult

| 字段 | 含义 |
| --- | --- |
| `TotalBytes` / `TotalBlocks` | 目标文件大小和分块数量 |
| `BytesReused` | 从 `localFile` 复用的字节数 |
| `ControlBytesDownloaded` | `.zsync` 控制文件大小 |
| `DataBytesDownloaded` | 从目标文件实际下载的字节数 |
| `BytesDownloaded` | `ControlBytesDownloaded + DataBytesDownloaded` |
| `ReusedBlocks` / `DownloadedBlocks` | 复用/下载的分块数量 |
| `HttpRequestCount` | 实际发出的 HTTP 请求数 |
| `WasAlreadyUpToDate` | 种子文件已经等于目标文件，未写入任何内容 |
| `UsedFullDownloadFallback` | 服务器返回 `200`，本次使用了全量下载回退 |
| `FileHashAlgorithm` / `FileHash` | 整文件哈希算法和期望的十六进制摘要 |
| `LocalFile` / `NewFile` / `RemoteUrl` / `ControlUrl` / `DataUrl` | 解析后的路径和 URL |

### ZsyncOptions

| 选项 | 默认值 | 含义 |
| --- | --- | --- |
| `MaxRangeBytes` | 4 MiB | 单个 Range 请求的最大字节数 |
| `MaxGapMergeBytes` | 16 KiB | 当两个缺失区间之间只隔着很小的可复用区域时，合并为一个请求，避免过多小请求。多下载的块仍会做 MD4 校验 |
| `AllowFullDownloadFallback` | `true` | 服务器不支持 Range 时，是否接受并校验 HTTP 200 全量响应 |
| `RetryCount` | 2 | 临时网络/服务器错误的重试次数 |
| `RetryDelayMilliseconds` | 500 | 首次重试延迟，之后每次翻倍 |
| `TimeoutSeconds` | 30 | 单次请求超时时间（`0` 表示使用 Unity 默认值） |
| `Headers` | 空 | 额外请求头，例如 CDN 鉴权信息 |
| `Progress` | `null` | 进度回调，在 Unity 主线程调用 |
| `CancellationToken` | `None` | 取消正在进行的更新 |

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

`ZsyncProgress` 提供 `Phase`、`CompletedBlocks`、`TotalBlocks`、`TotalBytes`、`BytesReused`、`DataBytesDownloaded` 和 `ControlBytesDownloaded`。`Fraction` 表示已完成块数的比例，而不是按下载字节计算的比例，因为复用块不消耗带宽。

## 如何让下载量尽量小

- 尽量保留最新的本地种子文件；种子越接近目标文件，需要下载的块越少。
- 设置 `MaxGapMergeBytes = 0` 可以只下载精确的缺失区间，避免为合并小间隙而多下载字节；代价是可能产生更多 HTTP 请求。
- `MaxRangeBytes` 只影响单个请求的大小和请求数量，不会减少实际需要下载的字节数；它主要用于控制内存和请求策略。
- 确保 CDN 对数据文件关闭 gzip，并正确支持 Range。压缩后的响应会破坏字节偏移，导致更新失败。
- 控制文件需要完整下载，但通常很小，主要下载量来自缺失的数据块。

## 存储路径与 WebGL

- 桌面端和移动端使用普通文件系统路径。
- WebGL 下，路径相对于 Unity 的 Emscripten 文件系统，也可以是绝对虚拟路径。
- 微信小游戏中，路径会解析到 `WX.env.USER_DATA_PATH` 下。该目录之外的文件不会持久化，因此 `localFile` 和 `newFile` 都应放在其中（例如 `"data/app.bin"`）。包内部通过 `WXFileSystemManager` 完成打开、截断、读取、写入、重命名和删除。
- WebGL 请求使用 `UnityWebRequest` 的 XHR 后端。自定义 `Headers` 必须被服务器的 CORS 策略允许。

## 注意事项

- 客户端实现了滚动校验分块匹配、MD4 分块校验，以及 SHA-256（兼容旧版 SHA-1）整文件校验。
- HTTP 请求串行执行，便于控制内存占用并兼容 CDN；Range 会按 `MaxRangeBytes` 合并/切分。
- `MaxGapMergeBytes` 只用于减少请求开销，不会信任额外下载的字节：每个块在写入前都会校验。
- 运行时代码集引用了微信 WebGL SDK 程序集（`Wx`），用于 `UNITY_WEBGL && !UNITY_EDITOR` 下的存储实现。如果项目不使用微信小游戏且没有该 SDK，请删除 `Runtime/ZsyncUnity.asmdef` 中的 `Wx` 引用，并删除 `Runtime/ZsyncWebGLStorage.cs`。
