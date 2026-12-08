#!/usr/bin/env dotnet
#:include CrossCheck.cs
#:property PublishAot=false
#:property AnalysisLevel=latest-recommended
#:property NoWarn=$(NoWarn);CA1031;CA1303;CA1305;CA1307;CA1310;CA1515;CA1812;CA1849;CA2007;CS1591
// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

// The read half of the external cross-check: runs ffprobe, exiftool, mediainfo, ffmpeg and flac, as black boxes, over
// the outputs tools/crosscheck/edits.cs wrote, and fails on a disagreement that allowlist.tsv does not list.
//
//   dotnet run tools/crosscheck/check.cs -- <out dir from edits.cs> [--allowlist FILE] [--jobs N] [--require-all]
//
// Shares no code with TagLibSharp2 (no #:project reference). See tools/README.md.

var scriptDir = Path.GetDirectoryName (AppContext.GetData ("EntryPointFilePath") as string) ?? Directory.GetCurrentDirectory ();
return CrossCheck.Run (args, scriptDir, Console.Out, Console.Error);
