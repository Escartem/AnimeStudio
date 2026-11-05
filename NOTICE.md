# License notice

AnimeStudio is built on several earlier projects and libraries, so not all of it is under the
same license. This file groups every part of the repository by license and gives the license
text or a link to it. Keep it with every copy or derivative of AnimeStudio.

| License | Applies to |
|---|---|
| [AnimeStudio License 1.0](#animestudio-license-10) | The code written for AnimeStudio v2 |
| [MIT](#mit-license) | The code inherited from AssetStudio and earlier AnimeStudio versions, and most libraries |
| [GPL 3.0](#gnu-general-public-license-30) | The Ooz decompressor |
| [BSD 2-Clause](#bsd-2-clause-license) | CSspv |
| [BSD 3-Clause](#bsd-3-clause-license) | libogg, libvorbis |
| [CC BY 4.0](#creative-commons-attribution-40) | Codicons, the menu icons |
| [Other terms](#other-terms) | vgmstream, miniaudio, Bouncy Castle, the Ooz compressor, the FBX SDK |

None of these licenses gives any rights to game data or assets opened, extracted or converted
with AnimeStudio. They belong to their respective owners.

## AnimeStudio License 1.0

Applies to all the code written for AnimeStudio v2, wherever it is in the repository: the new
files, and what was rewritten or changed in the older ones. Third party code keeps its own
license.

The v2 code can be used, modified and shared for free, as long as the original project is
credited and the code is not sold or used to make money through ads, paid access or paid
add-ons. The full terms are in [LICENSE](LICENSE).

## MIT License

The MIT License covers two groups. They share the license text below, each with its own
copyright holders.

### AnimeStudio's inherited code

What is left of the code from AssetStudio and from AnimeStudio before v2. A file can have both:
its older code stays under the MIT License, and what v2 changed in it is under the AnimeStudio
License. Code published before the AnimeStudio License was introduced also stays under the MIT
License.

```
Copyright (c) 2016 Radu
Copyright (c) 2016-2020 Perfare
Copyright (c) 2022-2024 Razmoth
Copyright (c) 2024-2026 Escartem
```

### Libraries under the MIT License

| Library | Copyright |
|---|---|
| ACL wrappers from before v2 (`AnimeStudio.ACL`) | Copyright (c) 2024 Razmoth, Copyright (c) 2025-2026 hrothgar |
| Animation Compression Library and RTM (`AnimeStudio.ACL/*/acl`, `*/rtm`) | Copyright (c) 2018 Nicholas Frechette & Animation Compression Library contributors |
| spdlog (`AnimeStudio.ACL/AnimeStudio.ACL.ZZZV2/spdlog`) | Copyright (c) 2015-present Gabi Melman & spdlog contributors |
| 3Dmigoto HLSL decompiler (`AnimeStudio.HLSLDecompiler`) | Copyright (c) the 3Dmigoto contributors |
| HLSLcc, the bytecode decoder used by the 3Dmigoto decompiler (`AnimeStudio.HLSLDecompiler`) | Copyright (c) James Jones and Unity Technologies |
| Avalonia, Avalonia.Controls.DataGrid, AvaloniaEdit | Copyright (c) 2013-2026 The AvaloniaUI Project |
| Dock | Copyright (c) Wiesław Šoltés |
| CommunityToolkit.Mvvm | Copyright (c) .NET Foundation and Contributors |
| SkiaSharp, HarfBuzzSharp, System.CommandLine | Copyright (c) Microsoft Corporation |
| OpenTK | Copyright (c) Team OpenTK |
| Newtonsoft.Json | Copyright (c) James Newton-King |
| MessagePack | Copyright (c) Yoshifumi Kawai and contributors |
| Mono.Cecil | Copyright (c) Jb Evain |
| Vortice.D3DCompiler | Copyright (c) Amer Koleci and Contributors |
| K4os.Hash.xxHash | Copyright (c) Milosz Krajewski |
| ZstdSharp | Copyright (c) Oleg Stepanischev |
| Kyaru.Texture2DDecoder | Copyright (c) 2020-2022 Kiruya Momochi, Copyright (c) 2020-2022 Perfare, Copyright (c) 2020 hozuki |

### License text

```
MIT License

Copyright (c) <the copyright holders listed above>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## GNU General Public License 3.0

| Library | Copyright |
|---|---|
| Ooz decompressor (`AnimeStudio.Ooz/kraken.cpp` and the files it uses) | Copyright (C) 2016 Powzix |

AnimeStudio loads it as a separate library (`AnimeStudio.Ooz.dll` / `libAnimeStudio.Ooz.so`),
and its source is in this repository. The license text is at
https://www.gnu.org/licenses/gpl-3.0.html.

## BSD 2-Clause License

| Library | Copyright |
|---|---|
| CSspv (`AnimeStudio.Utility/CSspv`) | Copyright (c) 2017, Matthäus G. Chajdas |

```
Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## BSD 3-Clause License

| Library | Copyright |
|---|---|
| libogg, libvorbis (built into `AnimeStudio.Audio`) | Copyright (c) 2002-2020 Xiph.Org Foundation |

```
Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

- Redistributions of source code must retain the above copyright notice,
  this list of conditions and the following disclaimer.

- Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

- Neither the name of the Xiph.org Foundation nor the names of its contributors
  may be used to endorse or promote products derived from this software without
  specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE FOUNDATION OR CONTRIBUTORS BE LIABLE FOR ANY
DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Creative Commons Attribution 4.0

| Work | Copyright |
|---|---|
| Codicons (`AnimeStudio.GUI/Styles/Icons.axaml`) | Copyright (c) Microsoft Corporation, https://github.com/microsoft/vscode-codicons |

The icons are converted from their SVG files to XAML path data, and the ones drawn on a 24px grid
are scaled to 16px. The license text is at https://creativecommons.org/licenses/by/4.0/legalcode.

## Other terms

| Library | Terms |
|---|---|
| vgmstream (`AnimeStudio.Audio/vgmstream`) | ISC-style license, Copyright (c) 2008-2025 Adam Gashlin, Fastelbja, Ronny Elfert, bnnm, Christopher Snowhill, NicknineTheEagle, bxaimc, Thealexbarney, CyberBotX, EdnessP, et al, see `COPYING` in the submodule |
| miniaudio (`AnimeStudio.Audio/miniaudio`) | Public domain or MIT-0, at your choice, see `LICENSE` in the submodule |
| Portable.BouncyCastle | Bouncy Castle license (MIT style), Copyright (c) 2000-2021 Legion of the Bouncy Castle Inc., see https://www.bouncycastle.org/csharp/licence.html |
| Ooz compressor (`AnimeStudio.Ooz/compr_*.cpp`) | Marked by its author as not GPL and usable for educational purposes only |
| Autodesk FBX SDK, linked into `AnimeStudio.FBXNative`, and its `libfbxsdk.so` shipped with the Linux build | Autodesk FBX SDK license agreement (redistributable component) |
