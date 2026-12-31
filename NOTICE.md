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

No license has been selected for this repository yet. If you intend to publish or redistribute it, add an explicit license first.
