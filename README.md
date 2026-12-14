# UmazVideoCompressor

A simple Windows drag-and-drop video compressor that hits a target file size (in MB or GB) with CPU, NVIDIA GPU, or AMD GPU encoding.

## Features

- **Drag & drop** a video onto the window, click to browse, or drop a file directly onto `UmazVideoCompressor.exe`
- **Target file size** in **MB** or **GB** (binary MB/GB matching Windows File Explorer)
- **Encoder options:**
  - **CPU (two-pass):** `libx264` or `libx265` for accurate file sizing and best quality
  - **NVIDIA GPU (NVENC):** `h264_nvenc` / `hevc_nvenc` with VBR multipass
  - **AMD GPU (AMF):** `h264_amf` / `hevc_amf` hardware encoding
- **Codecs:** H.264 (most compatible) and H.265 / HEVC (smaller files)
- **Auto-downscale:** Automatically lowers resolution when needed for small target sizes
- **Overshoot protection:** Automatically retries at a lower bitrate (up to 2 extra passes) if the output exceeds the target size
- **Automatic FFmpeg setup:** Downloads FFmpeg on first run if it is not already present

## Usage

1. Launch `UmazVideoCompressor.exe`.
2. Drag and drop a video onto the drop area (or click to browse).
3. Set your target size and unit (**MB** or **GB**).
4. Pick your encoder (**CPU**, **NVIDIA GPU**, or **AMD GPU**) and codec (**H.264** or **H.265**).
5. Click **Compress**.

### CLI Usage

You can also run it from the command line:

```text
UmazVideoCompressor.exe --cli <input> <target> <MB|GB> <cpu|nvidia|amd> [h264|h265] [output]
```

## Requirements

- Windows 10 / 11 (x64)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)

## Building from Source

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

## FFmpeg Note

FFmpeg binaries are **not** bundled in this repository or in the release archive. On first launch (when loading or compressing a video), `UmazVideoCompressor` checks the `ffmpeg\` folder next to the executable and your system `PATH`; if FFmpeg is missing, it offers to download it automatically. FFmpeg is developed by the FFmpeg team and licensed separately (GPL/LGPL depending on the build).

## License

This project is licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE) for details.

## Disclaimer

The application icon is based on a fan edit/meme of *Uma Musume: Pretty Derby* © Cygames, Inc. This is a free, non-commercial fan project and is not affiliated with, endorsed by, or sponsored by Cygames, Inc. The image will be removed immediately upon request from the rights holder.
