# Zsync for Unity / Unity Zsync 增量更新

[English](README.md) | [中文](README.zh-CN.md)

HTTP zsync updates for Unity: download only the byte ranges that changed, then verify the
reconstructed file. / 面向 Unity 的 HTTP zsync 增量更新：只下载变化的字节范围，并校验重建后的文件。

- API: `Task<ZsyncResult> Zsync.zsync(string localFile, string remoteUrl, string newFile, ZsyncOptions options = null)`
- Works in the Editor, players, WebGL, and WeChat mini games. / 支持 Editor、Player、WebGL 和微信小游戏。
- [English documentation](README.md)
- [中文文档](README.zh-CN.md)
