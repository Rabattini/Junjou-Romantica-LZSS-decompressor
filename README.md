# PS2 Junjou Romantica Unpacker / LZSS (YK LZ) - C# WPF

C# WPF port of the provided Python/Tkinter tool.

## Features
- Open any binary file
- Scan for signatures: YKLZ, PSS, ADX, AFS
- Extract segments based on found signature offsets
- Optional LZSS decompression for segments starting with YKLZ
- Dedicated YKLZ tab:
  - Scan all YKLZ headers inside the opened file
  - Decompress selected or all
  - Optionally limit chunk to next YKLZ header
  - Optionally save raw chunk
- Decompress a standalone .yklz file

## Build
- Visual Studio 2022
- .NET 8 SDK

Open `PS2JunjouUnpacker.sln` and build.

## Notes
This is a best-effort port of the original logic and naming conventions,
including the custom LZSS routine.
