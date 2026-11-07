# AnimeStudio.ACL

One library, `AnimeStudio.ACL.dll` (`libAnimeStudio.ACL.so` on Linux), with every ACL decoder the supported games need. Each comes from its own folder, built against the ACL copy in it, and exports its functions with its own prefix:

| Part | Folder | ACL | Used for | Exports |
| --- | --- | --- | --- | --- |
| MHY | `AnimeStudio.ACL.MHY` | 1.x | GI before 4.0, BH3, ZZZ CB1 | `MHY_DecompressClip`, `MHY_Dispose` |
| SR | `AnimeStudio.ACL.SR` | 1.x, HSR settings | HSR | `SR_DecompressClip`, `SR_Dispose` |
| DB | `AnimeStudio.ACL.DB` | 2.1 with miHoYo's version 100 | GI 4.0+, ZZZ | `DB_DecompressTracks`, `DB_Dispose` |
| ZZZV2 | `AnimeStudio.ACL.ZZZV2` | 2.1 HoYo variant | ZZZ 2.0+ | `ZZZV2_DecompressTracks`, `ZZZV2_GetLastDecompressError`, `ZZZV2_GetLastDecompressInfo`, `ZZZV2_Dispose` |

The C# side is `AnimeStudio.Utility/ACL/ACL.cs`. Every function takes 16 byte aligned buffers: ACL refuses anything else.

## Building

`AnimeStudio.ACL.vcxproj` on Windows (MSVC), the `AnimeStudio.ACL` target of `AnimeStudio.Libraries/CMakeLists.txt` with Zig for the other platforms, or `build-natives.ps1 <rid> ACL` for either. Both build the four parts with their own settings: C++20 for ZZZV2, C++14 for the others, AVX2 and precise floating point for SR on x64.

## One namespace per part

The four ACL copies are different versions that all live in the `acl` and `rtm` namespaces. Linked into one library as they are, the linker keeps a single copy of every inline function they share by name, and the parts then silently run each other's code. So each part is compiled with the namespaces renamed (`acl=acl_mhy`, `rtm=rtm_mhy`, and so on for `sr`, `db` and `zzzv2`), and the helper types of each wrapper are local to its file. A new part needs the same, or two parts sharing an ACL version end up mixing their code.

## Not built

`AnimeStudio.ACL.ZZZ` is unused: ZZZ decodes through the DB part, its stock ACL 2.1-wip copy rejects newer clips. The per-part `.vcxproj`, `.rc` and `dllmain.cpp` of ZZZV2 are left from when each part was its own library.
