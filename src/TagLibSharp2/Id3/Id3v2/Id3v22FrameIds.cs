// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// The ID3v2.3 frame ID of each ID3v2.2 frame. A tag read as v2.2 holds its frames under these IDs and is written as
/// v2.3, so every pair here is a v2.3 frame whose body has the v2.2 layout: the same fields, and text encodings
/// $00 (ISO-8859-1) and $01 (Unicode) only. PIC is the one exception; its 3-character image format is turned into a
/// MIME type when it is read (<see cref="Frames.PictureFrame.Read"/>).
/// </summary>
/// <remarks>
/// <para>The pairs follow the frame lists of ID3v2.2 §4 (https://id3.org/id3v2-00) and ID3v2.3 §4
/// (https://id3.org/id3v2.3.0). ID3v2.3 is the target because ID3v2.4 removed or reshaped several of them: TYE, TDA,
/// TIM and TRD (TDRC), TOR (TDOR), IPL (TIPL/TMCL), RVA (RVA2) and EQU (EQU2), and TSI is gone.</para>
/// <para>TCP, TS2, TSA, TSC, TSP and TST are not in ID3v2.2. They are the v2.2 IDs Apple uses for TCMP, TSO2, TSOA,
/// TSOC, TSOP and TSOT, and exiftool and mutagen read them that way.</para>
/// <para>CRM (encrypted meta frame, §4.20) has no v2.3 frame: v2.3 encrypts a frame with a header flag instead
/// (§3.3.1). It, experimental IDs and undeclared IDs have no entry. The frame walk steps over them by their size,
/// as §3 says a reader may ("a size descriptor that allows software to skip unknown frames"), so they are not
/// written back.</para>
/// </remarks>
internal static class Id3v22FrameIds
{
	static readonly Dictionary<string, string> ToV23 = new (StringComparer.Ordinal) {
		// §4.1 to §4.22, in that order.
		{ "UFI", "UFID" },
		{ "TT1", "TIT1" },
		{ "TT2", "TIT2" },
		{ "TT3", "TIT3" },
		{ "TP1", "TPE1" },
		{ "TP2", "TPE2" },
		{ "TP3", "TPE3" },
		{ "TP4", "TPE4" },
		{ "TCM", "TCOM" },
		{ "TXT", "TEXT" },
		{ "TLA", "TLAN" },
		{ "TCO", "TCON" },
		{ "TAL", "TALB" },
		{ "TPA", "TPOS" },
		{ "TRK", "TRCK" },
		{ "TRC", "TSRC" },
		{ "TYE", "TYER" },
		{ "TDA", "TDAT" },
		{ "TIM", "TIME" },
		{ "TRD", "TRDA" },
		{ "TMT", "TMED" },
		{ "TFT", "TFLT" },
		{ "TBP", "TBPM" },
		{ "TCR", "TCOP" },
		{ "TPB", "TPUB" },
		{ "TEN", "TENC" },
		{ "TSS", "TSSE" },
		{ "TOF", "TOFN" },
		{ "TLE", "TLEN" },
		{ "TSI", "TSIZ" },
		{ "TDY", "TDLY" },
		{ "TKE", "TKEY" },
		{ "TOT", "TOAL" },
		{ "TOA", "TOPE" },
		{ "TOL", "TOLY" },
		{ "TOR", "TORY" },
		{ "TXX", "TXXX" },
		{ "WAF", "WOAF" },
		{ "WAR", "WOAR" },
		{ "WAS", "WOAS" },
		{ "WCM", "WCOM" },
		{ "WCP", "WCOP" },
		{ "WPB", "WPUB" },
		{ "WXX", "WXXX" },
		{ "IPL", "IPLS" },
		{ "MCI", "MCDI" },
		{ "ETC", "ETCO" },
		{ "MLL", "MLLT" },
		{ "STC", "SYTC" },
		{ "ULT", "USLT" },
		{ "SLT", "SYLT" },
		{ "COM", "COMM" },
		{ "RVA", "RVAD" },
		{ "EQU", "EQUA" },
		{ "REV", "RVRB" },
		{ "PIC", "APIC" },
		{ "GEO", "GEOB" },
		{ "CNT", "PCNT" },
		{ "POP", "POPM" },
		{ "BUF", "RBUF" },
		{ "CRA", "AENC" },
		{ "LNK", "LINK" },
		// Apple's IDs for frames ID3v2.2 does not have.
		{ "TCP", "TCMP" },
		{ "TS2", "TSO2" },
		{ "TSA", "TSOA" },
		{ "TSC", "TSOC" },
		{ "TSP", "TSOP" },
		{ "TST", "TSOT" },
	};

	/// <summary>Gets the v2.3 ID of a v2.2 frame, or false when it has none.</summary>
	public static bool TryGetV23Id (string v22Id, out string v23Id)
	{
		if (ToV23.TryGetValue (v22Id, out var mapped)) {
			v23Id = mapped;
			return true;
		}

		v23Id = "";
		return false;
	}
}
