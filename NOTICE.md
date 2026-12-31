# Third-party notices

This repository contains original scripts and C# source code. It does not redistribute third-party drivers or applications.

## Runtime dependencies (not included)

- **Sunshine** — self-hosted game stream host by LizardByte.  
  https://github.com/LizardByte/Sunshine  
  Used as the streaming host; the repository references its `D:\Sunshine` install layout.
- **Parsec Virtual Display Driver (VDD)** — a user-mode indirect display driver from Parsec.  
  The driver must be installed and licensed separately. This project calls the already-installed driver through its control interface; no Parsec binaries are included.
- **nomi-san/parsec-vdd** — protocol documentation and reference for the Parsec VDD IOCTL interface. Copyright (c) 2023 Nguyen Duy; BSD-2-Clause license.  
  https://github.com/nomi-san/parsec-vdd
- **OPPO Pad 4 Pro** — client device used for tuning and validation. Product names and trademarks belong to their respective owners.

## Binaries in this repository

`sunshine-vdd/ParsecVddCtl.exe`, `ParsecVddKeeper.exe`, and `SunshineModeSwitcher.exe` are compiled from the C# sources in this repository using the script `build.ps1` and the .NET Framework C# compiler included with Windows. The `sunshine-vdd/setup-vdd-keeper.ps1` script is the supported way to deploy them.

## License

Original code and documentation in this repository are released under the MIT License. See [LICENSE](LICENSE).

The Parsec VDD IOCTL constants and protocol reference are based on
`nomi-san/parsec-vdd` (https://github.com/nomi-san/parsec-vdd), which is
distributed under the BSD-2-Clause license. To the extent the Parsec VDD
control code in this repository is derived from that protocol reference, the
following notice applies:

```text
BSD 2-Clause License

Copyright (c) 2023, Nguyen Duy <wuuyi123@gmail.com>
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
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
