# Componentes de terceros que se distribuyen

Solo lo que viaja dentro de una publicación de FrogLock. Lo que solo se usa para compilar o probar no se distribuye.

## .NET runtime

- **Componente:** `Microsoft.NETCore.App` 10.0.16, incluido en cada publicación self-contained (hoy, el worker de paquetes).
- **Licencia:** MIT. Copyright (c) .NET Foundation and Contributors.
- **Texto y avisos de terceros del runtime:** se copian en la carpeta de publicación (`LICENSE.TXT` y `THIRD-PARTY-NOTICES.TXT`) cuando se empaquete una release (F0-06). Fuente: https://github.com/dotnet/runtime

## Microsoft.Data.Sqlite

- **Componentes:** `Microsoft.Data.Sqlite` y `Microsoft.Data.Sqlite.Core` 11.0.1, dentro de `FrogLock.Infrastructure` (F0-11).
- **Licencia:** MIT. © Microsoft Corporation.
- **Fuente:** https://github.com/dotnet/efcore (paquete construido desde https://github.com/dotnet/dotnet)

## SQLitePCLRaw

- **Componentes:** `SQLitePCLRaw.core`, `SQLitePCLRaw.provider.e_sqlite3`, `SQLitePCLRaw.config.e_sqlite3` y `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5, que llegan con Microsoft.Data.Sqlite.
- **Licencia:** Apache-2.0. Copyright 2014-2025 SourceGear, LLC.
- **Fuente:** https://github.com/ericsink/SQLitePCL.raw

## SQLite

- **Componente:** la biblioteca nativa `e_sqlite3` 3.53.4 del paquete `SQLite` de SourceGear, compilada desde SQLite.
- **Licencia:** dominio público (https://sqlite.org/copyright.html). Empaquetado: Copyright 2014-2026 SourceGear, LLC.
- **Fuente:** https://sqlite.org/

## ValvePak

- **Componente:** `ValvePak` 7.2.0.221, dentro del worker de paquetes. Lee el árbol de los VPK.
- **Licencia:** MIT. Copyright © ValvePak Contributors.
- **Fuente:** https://github.com/ValveResourceFormat/ValvePak

## SharpCompress

- **Componente:** `SharpCompress` 0.50.12, recortado y compilado desde `third_party/SharpCompress`, dentro del worker de paquetes. Solo lee 7z. Código gestionado, sin bibliotecas nativas.
- **Licencia:** MIT. Copyright (c) 2014 Adam Hathcock.
- **Fuente:** https://github.com/adamhathcock/sharpcompress, commit `6dc071ecdd5ad2ae9a5c562e64260a3d590ce66f`.
- **Cambios:** la copia no lleva el código de RAR ni el PPMd, que derivan de UnRAR y cuya licencia se considera incompatible con GPL-3.0, ni los formatos y la escritura que FrogLock no usa. Incluye código derivado de Bouncy Castle (MIT), managed-lzma y ZstdSharp, según el README de SharpCompress.

## Blake3

- **Componente:** `Blake3` 3.0.2, dependencia de ValvePak, dentro del worker de paquetes. Código gestionado.
- **Licencia:** BSD-2-Clause. Copyright © Alexandre Mutel.
- **Fuente:** https://github.com/xoofx/Blake3.NET

## System.IO.Hashing

- **Componente:** `System.IO.Hashing` 10.0.10, dependencia de ValvePak, dentro del worker de paquetes.
- **Licencia:** MIT. Copyright © Microsoft Corporation.
- **Fuente:** https://github.com/dotnet/runtime

## NLayer

- **Componente:** `NLayer` 3.1.1, dentro del worker de paquetes. Decodifica MP3. Código gestionado, sin bibliotecas nativas.
- **Licencia:** MIT. Copyright © Mark Heath 2026. Autores: Mark Heath y Andrew Ward.
- **Fuente:** https://github.com/naudio/NLayer

## NVorbis

- **Componente:** `NVorbis` 0.10.5, dentro del worker de paquetes. Decodifica Ogg Vorbis. Código gestionado, sin bibliotecas nativas.
- **Licencia:** MIT. Copyright © 2020 Andrew Ward.
- **Fuente:** https://github.com/NVorbis/NVorbis

## Avalonia

- **Componentes:** `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Win32`, `Avalonia.Skia`, `Avalonia.HarfBuzz`, `Avalonia.Remote.Protocol`, `Avalonia.X11`, `Avalonia.FreeDesktop`, `Avalonia.FreeDesktop.AtSpi` y `Avalonia.Native` 12.2.1, dentro de `FrogLock.Desktop` (F0-28, F0-29).
- **Licencia:** MIT. Copyright (c) AvaloniaUI OÜ and contributors.
- **Fuente:** https://github.com/AvaloniaUI/Avalonia

## Avalonia.Controls.WebView

- **Componente:** `Avalonia.Controls.WebView` 12.1.2, dentro de `FrogLock.Desktop`. Muestra el reproductor de YouTube con el WebView2 instalado en Windows, que FrogLock no distribuye.
- **Licencia:** MIT. Copyright 2019-2026 © AvaloniaUI OÜ.
- **Fuente:** https://www.nuget.org/packages/Avalonia.Controls.WebView

## MicroCom.Runtime

- **Componente:** `MicroCom.Runtime` 0.11.7, dependencia de Avalonia.
- **Licencia:** MIT. Copyright (c) AvaloniaUI OÜ and contributors.
- **Fuente:** https://github.com/AvaloniaUI/MicroCom

## Tmds.DBus.Protocol

- **Componente:** `Tmds.DBus.Protocol` 0.94.1, dependencia de Avalonia.FreeDesktop. Sin uso en Windows.
- **Licencia:** MIT. Copyright (c) Tom Deseyn.
- **Fuente:** https://github.com/tmds/Tmds.DBus

## ANGLE

- **Componente:** `Avalonia.Angle.Windows.Natives` 2.1.27548.20260419: las bibliotecas nativas de ANGLE para Windows.
- **Licencia:** BSD-3-Clause. Copyright 2018 The ANGLE Project Authors. El texto completo viaja en el paquete (`LICENSE`).
- **Fuente:** https://chromium.googlesource.com/angle/angle

## SkiaSharp y Skia

- **Componentes:** `SkiaSharp` 3.119.4 y su biblioteca nativa `libSkiaSharp` (`SkiaSharp.NativeAssets.*`), dependencia de Avalonia.Skia. La misma versión va también dentro del worker publicado (`worker\libSkiaSharp.dll`), que decodifica con ella las imágenes del catálogo.
- **Licencia:** MIT (SkiaSharp, Copyright (c) 2015-2016 Xamarin, Inc., Copyright (c) 2017-2018 Microsoft Corporation). Skia: BSD-3-Clause, Copyright (c) 2011 Google Inc.
- **Decodificadores dentro de `libSkiaSharp`:** libpng (licencia de libpng), libjpeg-turbo (IJG, BSD-3-Clause y zlib), libwebp (BSD-3-Clause) y el decodificador GIF (MPL 1.1/GPL 2.0/LGPL 2.1), entre otros. Sus avisos completos están en `THIRD-PARTY-NOTICES.txt` del paquete `SkiaSharp.NativeAssets.Win32` 3.119.4, que también lista el DNG SDK de Adobe y piex: el worker no les pasa nada, porque solo admite PNG, JPEG, WebP y GIF por su firma.
- **Fuente:** https://github.com/mono/SkiaSharp, https://skia.org/

## HarfBuzzSharp y HarfBuzz

- **Componentes:** `HarfBuzzSharp` 8.3.1.3 y su biblioteca nativa `libHarfBuzzSharp` (`HarfBuzzSharp.NativeAssets.*`), dependencia de Avalonia.HarfBuzz.
- **Licencia:** MIT (HarfBuzzSharp, Copyright (c) Microsoft Corporation). HarfBuzz: «Old MIT», Copyright © 2010-2022 Google, Inc. y sus autores.
- **Fuente:** https://github.com/mono/SkiaSharp, https://github.com/harfbuzz/harfbuzz

## CommunityToolkit.Mvvm

- **Componente:** `CommunityToolkit.Mvvm` 8.4.2, dentro de `FrogLock.Desktop`.
- **Licencia:** MIT. Copyright © .NET Foundation and Contributors.
- **Fuente:** https://github.com/CommunityToolkit/dotnet

## Microsoft.Extensions

- **Componentes:** `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging`, `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options` y `Microsoft.Extensions.Primitives` 10.0.16.
- **Licencia:** MIT. Copyright (c) .NET Foundation and Contributors.
- **Fuente:** https://github.com/dotnet/runtime

## IBM Plex Sans e IBM Plex Mono

- **Componentes:** `IBMPlexSans-Regular`, `-Medium` y `-SemiBold` (IBM Plex Sans 1.3.6) e `IBMPlexMono-Regular` (IBM Plex Mono 2.5.0), embebidas en `FrogLock.Desktop` (`Assets/Fonts`).
- **Licencia:** SIL Open Font License 1.1, con «Plex» como nombre de fuente reservado. Copyright © 2017 IBM Corp. El texto completo está en `NOTICE` y en `Assets/Fonts/OFL.txt`.
- **Fuente:** https://github.com/IBM/plex (releases `@ibm/plex-sans@1.3.6` y `@ibm/plex-mono@2.5.0`).

## Fira Sans y Fira Sans Condensed

- **Componentes:** `FiraSans-Regular`, `-SemiBold`, `-ExtraBold` e `-Italic`, y `FiraSansCondensed-ExtraBoldItalic` y `-BlackItalic`, embebidas en `FrogLock.Desktop` (`Assets/Fonts`) para Estadísticas, Perfiles, Config e Inicio, sin modificar.
- **Licencia:** SIL Open Font License 1.1, sin nombre de fuente reservado. Copyright (c) 2012-2015, The Mozilla Foundation and Telefonica S.A. El texto completo está en `NOTICE` y en `Assets/Fonts/OFL.txt`.
- **Fuente:** https://github.com/googlefonts/FiraGFVersion, commit `a7d6892325d5b7382e426bea13bd3ef2c32bd53e`.

## Unbounded

- **Componente:** los trazos de «Frog» (Unbounded 700) y «Lock» (Unbounded 400) del título de la marca, en `FrogLock.Desktop` (`Theme/Brand.axaml`). La fuente no se distribuye.
- **Licencia:** SIL Open Font License 1.1, sin nombre de fuente reservado. Copyright 2022 The Unbounded Project Authors. El texto completo está en `NOTICE`.
- **Fuente:** https://github.com/googlefonts/unbounded, servida por Google Fonts (v12).

## Configs de rendimiento de OptimizationLock

- **Componente:** los valores de `ConVars` de cuatro configs, dentro de `FrogLock.Core` (`Personalization/Performance/PerformanceCatalogData.g.cs`): Eskay's Config, de Eskay; OptimizationLock y Sqooky's Max FPS, de Sqooky; y Kaizuchaneru's Minimum Spec, de Kaizuchaneru.
- **Licencia:** GPL-3.0. De sus autores. El texto es el de `LICENSE`.
- **Cambios:** `tools/performance-catalog.cs` copia cada valor tal cual, sin los comentarios, sin los que ya son los de serie, sin los que FrogLock no puede escribir y sin las secciones del motor. De un convar repetido se queda el último. La app enlaza cada config entera en este mismo commit.
- **Fuente:** https://github.com/Sqooky/OptimizationLock, commit `235825230e0d1a2402fc4ce26ca2de7af5a38c0e`.

## Configs de rendimiento de OptiLock

- **Componente:** los valores de `ConVars` de OptiLock FPS, OptiLock Potato y OptiLock Ultra Potato, de dacooderr, en el mismo archivo.
- **Licencia:** GPL-3.0. De su autor. El texto es el de `LICENSE`.
- **Cambios:** los mismos.
- **Fuente:** https://github.com/dacooderr/OptiLock, commit `906dacfa1679f919ff2b162690831ea81913e6df`.

## Clasificación de los convars

- **Componente:** qué convars cambian la cámara o lo que se ve en partida y en qué grupo se enseña cada uno, en `tools/performance-catalog.cs` y en el archivo que escribe. Parte de dos trabajos, con cambios y añadidos de FrogLock:
  - Deadlock Mod Manager, `packages/perf-catalog/curated` (`gameplay.ts`, `categories.ts`, `consensus.ts` y `convars.ts`). GPL-3.0. De sus autores. Fuente: https://github.com/deadlock-mod-manager/deadlock-mod-manager, commit `f1fcf538a8999ecd14c1d834fd6837901b7fb272`.
  - Grimoire, `scripts/performance-presets.json`. MIT. Copyright (c) 2025 esoc. Fuente: https://github.com/Slush97/grimoire, commit `e3d60e9ae40d741bc3f7048a072f8e9780e426ca`.
