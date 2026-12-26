# Voice Monitor

Voice Monitor is a Windows desktop app that plays your microphone through a selected output device with low latency. The interface follows the Windows display language at startup. Russian and English are available, with English used for other display languages.

## Use Voice Monitor

1. Open the app and select a microphone and an output device. You can also use the Windows defaults.
2. Connect headphones and select **Start monitoring**.
3. Adjust the monitoring volume. Enable noise suppression to reduce background sounds, or **Speech only** to mute the output during pauses.

In **Settings**, you can start monitoring automatically when the app opens and change the playback buffer. Use a smaller buffer for lower latency, or increase it if the sound breaks up.

## Build and run

On Windows with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), run this command from the repository root.

```powershell
dotnet run --project VoiceMonitor/VoiceMonitor.csproj
```

To build a standalone executable for 64-bit Windows, run the following command. The executable will be in `VoiceMonitor/bin/publish/win-x64`.

```powershell
dotnet publish VoiceMonitor/VoiceMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o VoiceMonitor/bin/publish/win-x64
```
