# .Net 3DS Toolkit
.Net 3DS Toolkit is a .NET library (`SkyEditor.CtrToolkit`, targeting .NET Standard 2.0 and .NET 11.0) and console application (`CtrToolkitConsole`) for extracting, inspecting, editing, and rebuilding Nintendo 3DS ROMs.

## Current Features
* Extract and rebuild decrypted CCI / NCSD (`.3ds`) files
* Extract and rebuild decrypted CIA files, and convert between decrypted CCI / NCSD (`.3ds`) and CIA
* Extract and rebuild decrypted CXI / NCCH partitions (including Header, ExHeader, ExeFS, RomFS, PlainRegion, and Logo)
* Extract and rebuild decrypted RomFS files
* Extract and rebuild decrypted ExeFS files
* Virtual file system (`CtrFileSystem` implementing `SkyEditor.IO.FileSystem.IFileSystem`) to read files without full extraction and stage in-place edits before saving with `ThreeDsRom.Save`
* Load unpacked ROM directories directly via `ThreeDsRom.LoadFromDirectory`
* Console interface (`CtrToolkitConsole`) to unpack ROMs to a directory or pack a directory into an NCSD (`.3ds`) or CIA (`.cia`) file:
  ```
  CtrToolkitConsole <Input> <Output> [--format <ncsd|cia>]
  ```

## Credits

* 3dbrew.org for documentation
* SciresM for [RomFS-Builder](https://github.com/SciresM/RomFS-Builder), which was adapted for use in this project
