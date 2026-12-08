// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The built rows a <see cref="KnownFailureAttribute"/> with <see cref="KnownFailureAttribute.Listed"/> covers, by list
/// name: each row's arguments joined by spaces, one row per line. A list holds exactly the built rows that fail for its
/// issue, so a row that passes today is never hidden by the issue, and a row that is fixed fails until its line goes.
/// When a contract's rows change, a list is regenerated from a run of the contract with no known failure applied.
/// </summary>
public static class KnownFailureRows
{
	static readonly Dictionary<string, HashSet<string>> ByName = [];

	static KnownFailureRows ()
	{
		Add ("AudioProperties.285", """
			ape clear path-async
			ape pictures-two path
			ape title-long inplace-async
			ape.bare pictures-two span
			ape.bare title-long path-other
			mpc pictures-two inplace-async
			mpc title-long inplace
			mpc.bare pictures-two path-other
			mpc.bare title-long path-async
			mpc.sv7 clear inplace-async
			mpc.sv7 pictures-two inplace
			mpc.sv7 title-long span-async
			oga pictures-two path-other
			oga title-long path-async
			oga.headers pictures-two inplace
			oga.headers title-long span-async
			opus.chained title-long inplace
			opus title-long inplace-async
			opus.empty title-long path-other
			wv pictures-two path-async
			wv title-long path
			wv.bare pictures-two span-async
			wv.bare title-long span
			wv.riff pictures-two path
			wv.riff title-long inplace-async
			""");
		Add ("Clear.280.v23", """
			mp3.v23 span async-stream
			mp3.v23 span-async noseek
			""");
		Add ("Clear.269", """
			aac inplace format-path
			aac inplace-async format-async-path
			aac path path
			aac path-async async-path
			aac path-other format-path
			aac span format-async-path
			aac span-async path
			dff inplace format-async-path
			dff inplace-async path
			dff path data
			dff path-async format-path
			dff path-other format-async-path
			dff span path
			dff span-async async-path
			dsf inplace async-path
			dsf inplace-async format-path
			dsf path format-async-path
			dsf path-async path
			dsf path-other async-path
			dsf span stream
			dsf span-async async-stream
			mp3.v24 inplace format-async-path
			mp3.v24 inplace-async path
			mp3.v24 path async-path
			mp3.v24 path-async format-path
			mp3.v23 inplace format-path
			mp3.v23 inplace-async format-async-path
			mp3.v23 path path
			mp3.v23 path-async async-path
			mp3.v23 path-other format-path
			mp3.v24 path-other format-async-path
			mp3.v24+v1 inplace async-path
			mp3.v24+v1 inplace-async format-path
			mp3.v24+v1 path format-async-path
			mp3.v24+v1 path-async path
			mp3.v24+v1 path-other async-path
			mpg inplace format-async-path
			mpg inplace-async path
			mpg path async-path
			mpg path-async format-path
			mpg path-other format-async-path
			""");
		Add ("ReadBack.263.271", """
			aac Id3v2Tag.v3 inplace path ascii
			aac Id3v2Tag.v3 inplace-async async-path unicode
			aac Id3v2Tag.v3 path format-path ascii
			aac Id3v2Tag.v3 path-async format-async-path unicode
			aac Id3v2Tag.v3 path-other path ascii
			aac Id3v2Tag.v3 span async-path unicode
			aac Id3v2Tag.v3 span-async stream ascii
			aac.ape Id3v2Tag.v3 inplace path ascii
			aac.ape Id3v2Tag.v3 inplace-async async-path unicode
			aac.ape Id3v2Tag.v3 path format-path ascii
			aac.ape Id3v2Tag.v3 path-async format-async-path unicode
			aac.ape Id3v2Tag.v3 path-other path ascii
			aac.ape Id3v2Tag.v3 span async-path unicode
			aac.ape Id3v2Tag.v3 span-async stream ascii
			aac.bare Id3v2Tag.v3 inplace format-async-path unicode
			aac.bare Id3v2Tag.v3 inplace-async path ascii
			aac.bare Id3v2Tag.v3 path async-path unicode
			aac.bare Id3v2Tag.v3 path-async format-path ascii
			aac.bare Id3v2Tag.v3 path-other format-async-path unicode
			aac.bare Id3v2Tag.v3 span path ascii
			aac.bare Id3v2Tag.v3 span-async async-path unicode
			aif Id3v2Tag.v3 inplace async-path unicode
			aif Id3v2Tag.v3 inplace-async format-path ascii
			aif Id3v2Tag.v3 path data unicode
			aif Id3v2Tag.v3 path-async format-path ascii
			aif Id3v2Tag.v3 path-other format-async-path unicode
			aif.id3 Id3v2Tag.v3 inplace format-path ascii
			aif.id3 Id3v2Tag.v3 inplace-async format-async-path unicode
			aif.id3 Id3v2Tag.v3 path format-path ascii
			aif.id3 Id3v2Tag.v3 path-async format-async-path unicode
			aif.id3 Id3v2Tag.v3 path-other path ascii
			avi Id3v2Tag.v3 inplace async-path unicode
			avi Id3v2Tag.v3 inplace-async format-path ascii
			avi Id3v2Tag.v3 path format-async-path unicode
			avi Id3v2Tag.v3 path-async path ascii
			avi Id3v2Tag.v3 path-other async-path unicode
			avi Id3v2Tag.v3 span format-path ascii
			avi Id3v2Tag.v3 span-async format-async-path unicode
			dff Id3v2Tag.v3 inplace format-path ascii
			dff Id3v2Tag.v3 inplace-async format-async-path unicode
			dff Id3v2Tag.v3 path format-path ascii
			dff Id3v2Tag.v3 path-async format-async-path unicode
			dff Id3v2Tag.v3 path-other path ascii
			dff Id3v2Tag.v3 span format-async-path unicode
			dff Id3v2Tag.v3 span-async path ascii
			dff.bare Id3v2Tag.v3 inplace async-path unicode
			dff.bare Id3v2Tag.v3 inplace-async format-path ascii
			dff.bare Id3v2Tag.v3 path data unicode
			dff.bare Id3v2Tag.v3 path-async format-path ascii
			dff.bare Id3v2Tag.v3 path-other format-async-path unicode
			dff.bare Id3v2Tag.v3 span format-path ascii
			dff.bare Id3v2Tag.v3 span-async format-async-path unicode
			dsf Id3v2Tag.v3 inplace format-path ascii
			dsf Id3v2Tag.v3 inplace-async format-async-path unicode
			dsf Id3v2Tag.v3 path path ascii
			dsf Id3v2Tag.v3 path-async async-path unicode
			dsf Id3v2Tag.v3 path-other format-path ascii
			dsf Id3v2Tag.v3 span format-async-path unicode
			dsf Id3v2Tag.v3 span-async path ascii
			dsf.bare Id3v2Tag.v3 inplace async-path unicode
			dsf.bare Id3v2Tag.v3 inplace-async format-path ascii
			dsf.bare Id3v2Tag.v3 path format-async-path unicode
			dsf.bare Id3v2Tag.v3 path-async path ascii
			dsf.bare Id3v2Tag.v3 path-other async-path unicode
			dsf.bare Id3v2Tag.v3 span format-path ascii
			dsf.bare Id3v2Tag.v3 span-async format-async-path unicode
			mp3.bare Id3v2Tag.v3 inplace format-path ascii
			mp3.bare Id3v2Tag.v3 inplace-async format-async-path unicode
			mp3.bare Id3v2Tag.v3 path path ascii
			mp3.bare Id3v2Tag.v3 path-async async-path unicode
			mp3.bare Id3v2Tag.v3 path-other format-path ascii
			mp3.bare Id3v2Tag.v3 span format-async-path unicode
			mp3.bare Id3v2Tag.v3 span-async path ascii
			mp3.v1 Id3v2Tag.v3 inplace format-async-path unicode
			mp3.v1 Id3v2Tag.v3 inplace-async path ascii
			mp3.v1 Id3v2Tag.v3 path async-path unicode
			mp3.v1 Id3v2Tag.v3 path-async format-path ascii
			mp3.v1 Id3v2Tag.v3 path-other format-async-path unicode
			mp3.v1 Id3v2Tag.v3 span path ascii
			mp3.v1 Id3v2Tag.v3 span-async async-path unicode
			mp3.v23 Id3v2Tag inplace format-path ascii
			mp3.v23 Id3v2Tag inplace-async format-async-path unicode
			mp3.v23 Id3v2Tag path path ascii
			mp3.v23 Id3v2Tag path-async async-path unicode
			mp3.v23 Id3v2Tag path-other format-path ascii
			mp3.v23 Id3v2Tag span format-async-path unicode
			mp3.v23 Id3v2Tag span-async path ascii
			mp3.v23 Id3v2Tag.v3 inplace format-async-path unicode
			mp3.v23 Id3v2Tag.v3 inplace-async path ascii
			mp3.v23 Id3v2Tag.v3 path async-path unicode
			mp3.v23 Id3v2Tag.v3 path-async format-path ascii
			mp3.v23 Id3v2Tag.v3 path-other format-async-path unicode
			mp3.v23 Id3v2Tag.v3 span path ascii
			mp3.v23 Id3v2Tag.v3 span-async async-path unicode
			mp3.v23 view inplace path ascii
			mp3.v23 view inplace-async async-path unicode
			mp3.v23 view path format-path ascii
			mp3.v23 view path-async format-async-path unicode
			mp3.v23 view path-other path ascii
			mp3.v23 view span data unicode
			mp3.v23 view span-async format-path ascii
			mp3.v24 Id3v2Tag.v3 inplace format-async-path unicode
			mp3.v24 Id3v2Tag.v3 inplace-async path ascii
			mp3.v24 Id3v2Tag.v3 path async-path unicode
			mp3.v24 Id3v2Tag.v3 path-async format-path ascii
			mp3.v24 Id3v2Tag.v3 path-other format-async-path unicode
			mp3.v24 Id3v2Tag.v3 span path ascii
			mp3.v24 Id3v2Tag.v3 span-async async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 inplace path ascii
			mp3.v24+v1 Id3v2Tag.v3 inplace-async async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 path format-path ascii
			mp3.v24+v1 Id3v2Tag.v3 path-async format-async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 path-other path ascii
			mp3.v24+v1 Id3v2Tag.v3 span async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 span-async stream ascii
			mpg Id3v2Tag.v3 inplace format-async-path unicode
			mpg Id3v2Tag.v3 inplace-async path ascii
			mpg Id3v2Tag.v3 path async-path unicode
			mpg Id3v2Tag.v3 path-async format-path ascii
			mpg Id3v2Tag.v3 path-other format-async-path unicode
			mpg Id3v2Tag.v3 span path ascii
			mpg Id3v2Tag.v3 span-async async-path unicode
			mpg.bare Id3v2Tag.v3 inplace format-path ascii
			mpg.bare Id3v2Tag.v3 inplace-async format-async-path unicode
			mpg.bare Id3v2Tag.v3 path path ascii
			mpg.bare Id3v2Tag.v3 path-async async-path unicode
			mpg.bare Id3v2Tag.v3 path-other format-path ascii
			mpg.bare Id3v2Tag.v3 span format-async-path unicode
			mpg.bare Id3v2Tag.v3 span-async path ascii
			wav Id3v2Tag.v3 inplace async-path unicode
			wav Id3v2Tag.v3 inplace-async format-path ascii
			wav Id3v2Tag.v3 path data unicode
			wav Id3v2Tag.v3 path-async format-path ascii
			wav Id3v2Tag.v3 path-other format-async-path unicode
			wav.id3v23 Id3v2Tag inplace async-path unicode
			wav.id3v23 Id3v2Tag inplace-async format-path ascii
			wav.id3v23 Id3v2Tag path data unicode
			wav.id3v23 Id3v2Tag path-async format-path ascii
			wav.id3v23 Id3v2Tag path-other format-async-path unicode
			wav.id3v23 Id3v2Tag.v3 inplace format-path ascii
			wav.id3v23 Id3v2Tag.v3 inplace-async format-async-path unicode
			wav.id3v23 Id3v2Tag.v3 path format-path ascii
			wav.id3v23 Id3v2Tag.v3 path-async format-async-path unicode
			wav.id3v23 Id3v2Tag.v3 path-other path ascii
			wav.id3v23 view inplace path ascii
			wav.id3v23 view inplace-async async-path unicode
			wav.id3v23 view path noseek ascii
			wav.id3v23 view path-async data unicode
			wav.id3v23 view path-other format-path ascii
			wav.info Id3v2Tag.v3 inplace async-path unicode
			wav.info Id3v2Tag.v3 inplace-async format-path ascii
			wav.info Id3v2Tag.v3 path data unicode
			wav.info Id3v2Tag.v3 path-async format-path ascii
			wav.info Id3v2Tag.v3 path-other format-async-path unicode
			""");
		Add ("ReadBack.280", """
			aa view span data unicode
			aa.bare view span data unicode
			aac Id3v2Tag.v4 span stream ascii
			aac Id3v2Tag.v4 span-async async-stream unicode
			aac view span data unicode
			aac.ape Id3v2Tag.v4 span stream ascii
			aac.ape Id3v2Tag.v4 span-async async-stream unicode
			aac.ape view span data unicode
			aac.bare Id3v2Tag.v4 span-async stream ascii
			aac.bare view span data unicode
			flac view span data unicode
			flac.bare view span data unicode
			flac.picture view span data unicode
			mp3.bare view span data unicode
			mp3.v1 Id3v2Tag.v4 span-async stream ascii
			mp3.v23 Id3v2Tag.v4 span-async stream ascii
			mp3.v23 view span data unicode
			mp3.v24+v1 Id3v2Tag.v3 span-async stream ascii
			aac Id3v2Tag.v3 span-async stream ascii
			aac.ape Id3v2Tag.v3 span-async stream ascii
			mp3.v24 Id3v2Tag.v4 span-async stream ascii
			mp3.v24 view span data unicode
			mp3.v24+v1 Id3v2Tag.v4 span stream ascii
			mp3.v24+v1 Id3v2Tag.v4 span-async async-stream unicode
			mp3.v24+v1 view span data unicode
			mpg Id3v2Tag.v4 span-async stream ascii
			mpg view span data unicode
			mpg.bare view span data unicode
			""");
		Add ("Refusal.281", """
			dff.bare new:Id3v2Tag.v3 inplace-async skip-stream
			dff.bare new:Id3v2Tag.v3 path-other stream
			dff.bare new:Id3v2Tag.v4 inplace-async skip-data
			dff.bare new:Id3v2Tag.v4 path-other async-stream
			dsf.bare new:Id3v2Tag.v3 inplace-async skip-stream
			dsf.bare new:Id3v2Tag.v3 path-async skip-path
			dsf.bare new:Id3v2Tag.v3 span skip-async-path
			dsf.bare new:Id3v2Tag.v4 inplace-async skip-data
			dsf.bare new:Id3v2Tag.v4 path-async skip-stream
			dsf.bare new:Id3v2Tag.v4 span-async skip-path
			""");
		Add ("SaveAfterSave.269", """
			aac clear clear span path
			aac clear custom span-async path
			aac clear custom-remove inplace-async async-path
			aac clear drop:ApeTag inplace async-path
			aac clear drop:Id3v1Tag path-other format-async-path
			aac clear drop:Id3v2Tag inplace-async async-path
			aac clear new:ApeTag path format-path
			aac clear new:Id3v2Tag.v3 path-async format-path
			aac clear none path-other path
			aac clear picture inplace async-path
			aac clear pictures-none path-other format-async-path
			aac clear pictures-two path format-path
			aac clear title span-async async-path
			aac clear title-long inplace-async format-path
			aac clear title-null path-async format-async-path
			aac clear writeback path-async format-path
			aac custom clear path format-async-path
			aac custom-remove clear path-async format-path
			aac custom-remove title-null inplace-async async-path
			aac drop:ApeTag clear span-async format-path
			aac drop:ApeTag title-null path-other format-path
			aac drop:Id3v1Tag clear inplace-async path
			aac drop:Id3v1Tag title-null span-async path
			aac new:ApeTag clear inplace async-path
			aac new:ApeTag title-null span async-path
			aac new:Id3v1Tag clear path format-async-path
			aac new:Id3v1Tag title-null inplace format-async-path
			aac new:Id3v2Tag.v3 clear path-other async-path
			aac none clear inplace-async format-async-path
			aac none title-null span-async format-async-path
			aac pictures-none clear inplace-async path
			aac pictures-none title-null span-async data
			aac pictures-two clear inplace async-path
			aac title clear path format-path
			aac title title-null inplace format-path
			aac title-long clear path-async async-path
			aac title-long title-null inplace-async async-path
			aac title-null clear path-other path
			aac title-null custom-remove inplace format-path
			aac title-null drop:ApeTag span-async async-path
			aac title-null drop:Id3v1Tag path-async format-async-path
			aac title-null drop:Id3v2Tag inplace async-path
			aac title-null new:ApeTag inplace-async format-path
			aac title-null new:Id3v2Tag.v3 path format-path
			aac title-null new:Id3v2Tag.v4 path-other format-async-path
			aac title-null none path-async path
			aac title-null performers path-other async-path
			aac title-null picture span-async format-path
			aac title-null pictures-none path-async path
			aac title-null pictures-two inplace-async format-async-path
			aac title-null title span async-path
			aac title-null title-long inplace format-path
			aac title-null title-null path path
			aac title-null writeback path format-async-path
			aac writeback clear path-other async-path
			aac writeback title-null path path
			aac.ape new:Id3v2Tag.v3 clear path-other async-path
			aac.bare custom clear path format-async-path
			aac.bare custom custom-remove span async-path
			aac.bare picture pictures-none span format-path
			aac.bare pictures-two clear inplace async-path
			aac.bare pictures-two pictures-none span-async async-path
			aac.bare title clear path format-path
			aac.bare title title-null inplace format-path
			aac.bare title-long clear path-async async-path
			aac.bare title-long title-null inplace-async async-path
			dff clear clear span path
			dff clear custom span-async stream
			dff clear custom-remove inplace-async async-path
			dff clear drop:Id3v2Tag inplace async-path
			dff clear new:Id3v2Tag.v3 path format-path
			dff clear new:Id3v2Tag.v4 path-other format-async-path
			dff clear none path-other noseek
			dff clear performers span path
			dff clear picture inplace async-path
			dff clear pictures-none path-other data
			dff clear pictures-two path noseek
			dff clear title span-async async-stream
			dff clear title-long inplace-async format-path
			dff clear title-null path-async async-path
			dff clear writeback path-async format-path
			dff custom clear path format-async-path
			dff custom-remove clear path-async format-path
			dff custom-remove title-null inplace-async async-path
			dff new:Id3v2Tag.v3 clear inplace async-path
			dff new:Id3v2Tag.v4 clear inplace-async path
			dff none clear inplace-async format-async-path
			dff none title-null span-async format-async-path
			dff performers clear span data
			dff picture clear span-async noseek
			dff pictures-none clear inplace-async path
			dff pictures-none title-null span-async format-async-path
			dff pictures-two clear inplace async-path
			dff title clear path noseek
			dff title title-null inplace format-path
			dff title-long clear path-async format-async-path
			dff title-long title-null inplace-async async-path
			dff title-null clear path-other format-path
			dff title-null custom span async-stream
			dff title-null custom-remove inplace format-path
			dff title-null drop:Id3v2Tag span-async async-path
			dff title-null new:Id3v2Tag.v3 inplace-async format-path
			dff title-null new:Id3v2Tag.v4 path-async data
			dff title-null none path-async path
			dff title-null performers path-other async-path
			dff title-null picture span-async format-path
			dff title-null pictures-none path-async noseek
			dff title-null pictures-two inplace-async format-async-path
			dff title-null title span async-stream
			dff title-null title-long inplace format-path
			dff title-null title-null path path
			dff title-null writeback path async-path
			dff writeback clear path-other async-path
			dff writeback title-null path format-path
			dff.bare custom clear path format-async-path
			dff.bare custom custom-remove span async-path
			dff.bare performers clear span data
			dff.bare picture clear span-async noseek
			dff.bare picture pictures-none span format-path
			dff.bare pictures-two clear inplace async-path
			dff.bare pictures-two pictures-none span-async async-path
			dff.bare title clear path noseek
			dff.bare title title-null inplace format-path
			dff.bare title-long clear path-async format-async-path
			dff.bare title-long title-null inplace-async async-path
			dsf clear clear span path
			dsf clear custom span-async stream
			dsf clear custom-remove inplace-async async-path
			dsf clear drop:Id3v2Tag inplace async-path
			dsf clear new:Id3v2Tag.v3 path format-path
			dsf clear new:Id3v2Tag.v4 path-other format-async-path
			dsf clear none path-other path
			dsf clear performers span path
			dsf clear picture inplace async-path
			dsf clear pictures-none path-other format-async-path
			dsf clear pictures-two path format-path
			dsf clear title span-async async-stream
			dsf clear title-long inplace-async format-path
			dsf clear title-null path-async format-async-path
			dsf clear writeback path-async format-path
			dsf custom clear path format-async-path
			dsf custom-remove clear path-async format-path
			dsf new:Id3v2Tag.v3 clear inplace async-path
			dsf new:Id3v2Tag.v4 clear inplace-async path
			dsf none clear inplace-async format-async-path
			dsf performers clear span data
			dsf picture clear span-async noseek
			dsf pictures-none clear inplace-async path
			dsf pictures-two clear inplace async-path
			dsf title clear path format-path
			dsf title-long clear path-async async-path
			dsf title-null clear path-other path
			dsf writeback clear path-other async-path
			dsf.bare custom clear path format-async-path
			dsf.bare custom custom-remove span async-path
			dsf.bare performers clear span data
			dsf.bare picture clear span-async noseek
			dsf.bare picture pictures-none span format-path
			dsf.bare pictures-two clear inplace async-path
			dsf.bare pictures-two pictures-none span-async async-path
			dsf.bare title clear path format-path
			dsf.bare title title-null inplace format-path
			dsf.bare title-long clear path-async async-path
			dsf.bare title-long title-null inplace-async async-path
			flac.bare custom clear path format-async-path
			flac.bare custom custom-remove span async-path
			flac.bare title clear path format-path
			flac.bare title title-null inplace format-path
			flac.bare title-long clear path-async async-path
			flac.bare title-long title-null inplace-async async-path
			flac.picture custom clear path format-async-path
			flac.picture custom custom-remove span async-path
			flac.picture title clear path format-path
			flac.picture title title-null inplace format-path
			flac.picture title-long clear path-async async-path
			flac.picture title-long title-null inplace-async async-path
			mp3.bare custom clear path format-async-path
			mp3.bare custom custom-remove span async-path
			mp3.bare picture pictures-none span format-path
			mp3.bare pictures-two clear inplace async-path
			mp3.bare pictures-two pictures-none span-async async-path
			mp3.bare title clear path format-path
			mp3.bare title title-null inplace format-path
			mp3.bare title-long clear path-async async-path
			mp3.bare title-long title-null inplace-async async-path
			mp3.v1 new:Id3v2Tag.v3 clear path async-path
			mp3.v1 new:Id3v2Tag.v4 clear path-async path
			mp3.v23 clear clear span path
			mp3.v23 clear custom-remove inplace-async format-async-path
			mp3.v23 clear drop:Id3v1Tag inplace async-path
			mp3.v23 clear drop:Id3v2Tag path-other format-async-path
			mp3.v23 clear new:Id3v1Tag path format-path
			mp3.v23 clear new:Id3v2Tag.v4 inplace-async async-path
			mp3.v23 clear none path-other format-path
			mp3.v23 clear performers span format-path
			mp3.v23 clear picture inplace format-async-path
			mp3.v23 clear pictures-none path-other async-path
			mp3.v23 clear pictures-two path path
			mp3.v23 clear title-long inplace-async path
			mp3.v23 clear title-null path-async async-path
			mp3.v23 clear writeback path-async path
			mp3.v23 custom clear path format-async-path
			mp3.v23 custom-remove clear path-async format-path
			mp3.v23 custom-remove title-null inplace-async format-async-path
			mp3.v23 drop:Id3v1Tag clear span-async path
			mp3.v23 drop:Id3v1Tag title-null path-other path
			mp3.v23 new:Id3v1Tag clear inplace format-async-path
			mp3.v23 new:Id3v2Tag.v3 clear path async-path
			mp3.v23 new:Id3v2Tag.v4 clear path-async path
			mp3.v23 none clear inplace-async format-async-path
			mp3.v23 none title-null span-async format-async-path
			mp3.v23 pictures-none clear inplace-async path
			mp3.v23 pictures-none title-null span-async async-stream
			mp3.v23 pictures-two clear inplace async-path
			mp3.v23 title clear path format-path
			mp3.v23 title title-null inplace format-path
			mp3.v23 title-long clear path-async async-path
			mp3.v23 title-long title-null inplace-async async-path
			mp3.v23 title-null clear path-other path
			mp3.v23 title-null custom-remove inplace format-path
			mp3.v23 title-null drop:Id3v1Tag span-async async-path
			mp3.v23 title-null drop:Id3v2Tag path-async format-async-path
			mp3.v23 title-null new:Id3v1Tag inplace-async format-path
			mp3.v23 title-null new:Id3v2Tag.v4 inplace async-path
			mp3.v23 title-null none path-async format-path
			mp3.v23 title-null performers path-other async-path
			mp3.v23 title-null picture span-async format-path
			mp3.v23 title-null pictures-none path-async path
			mp3.v23 title-null pictures-two inplace-async format-async-path
			mp3.v23 title-null title-long inplace path
			mp3.v23 title-null title-null path path
			mp3.v23 title-null writeback path format-async-path
			mp3.v23 writeback clear path-other async-path
			mp3.v23 writeback title-null path format-path
			mp3.v24 clear clear span path
			mp3.v24 clear custom-remove inplace-async format-async-path
			mp3.v24 clear drop:Id3v1Tag inplace async-path
			mp3.v24 clear drop:Id3v2Tag path-other format-async-path
			mp3.v24 clear new:Id3v1Tag path format-path
			mp3.v24 clear new:Id3v2Tag.v4 inplace-async async-path
			mp3.v24 clear none path-other format-path
			mp3.v24 clear performers span format-path
			mp3.v24 clear picture inplace format-async-path
			mp3.v24 clear pictures-none path-other async-path
			mp3.v24 clear pictures-two path path
			mp3.v24 clear title-long inplace-async path
			mp3.v24 clear title-null path-async async-path
			mp3.v24 clear writeback path-async path
			mp3.v24 custom clear path format-async-path
			mp3.v24 custom-remove clear path-async format-path
			mp3.v24 custom-remove title-null inplace-async format-async-path
			mp3.v24 drop:Id3v1Tag clear span-async path
			mp3.v24 drop:Id3v1Tag title-null path-other path
			mp3.v24 new:Id3v1Tag clear inplace format-async-path
			mp3.v24 new:Id3v2Tag.v3 clear path async-path
			mp3.v24 new:Id3v2Tag.v4 clear path-async path
			mp3.v24 none clear inplace-async format-async-path
			mp3.v24 none title-null span-async format-async-path
			mp3.v24 pictures-none clear inplace-async path
			mp3.v24 pictures-none title-null span-async async-stream
			mp3.v24 pictures-two clear inplace async-path
			mp3.v24 title clear path format-path
			mp3.v24 title title-null inplace format-path
			mp3.v24 title-long clear path-async async-path
			mp3.v24 title-long title-null inplace-async async-path
			mp3.v24 title-null clear path-other path
			mp3.v24 title-null custom-remove inplace format-path
			mp3.v24 title-null drop:Id3v1Tag span-async async-path
			mp3.v24 title-null drop:Id3v2Tag path-async format-async-path
			mp3.v24 title-null new:Id3v1Tag inplace-async format-path
			mp3.v24 title-null new:Id3v2Tag.v4 inplace async-path
			mp3.v24 title-null none path-async format-path
			mp3.v24 title-null performers path-other async-path
			mp3.v24 title-null picture span-async format-path
			mp3.v24 title-null pictures-none path-async path
			mp3.v24 title-null pictures-two inplace-async format-async-path
			mp3.v24 title-null title-long inplace path
			mp3.v24 title-null title-null path path
			mp3.v24 title-null writeback path format-async-path
			mp3.v24 writeback clear path-other async-path
			mp3.v24 writeback title-null path format-path
			mp3.v24+v1 clear clear span path
			mp3.v24+v1 clear custom-remove inplace-async format-async-path
			mp3.v24+v1 clear drop:Id3v1Tag inplace async-path
			mp3.v24+v1 clear drop:Id3v2Tag path-other format-async-path
			mp3.v24+v1 clear new:Id3v1Tag path format-path
			mp3.v24+v1 clear new:Id3v2Tag.v4 inplace-async async-path
			mp3.v24+v1 clear none path-other format-path
			mp3.v24+v1 clear performers span format-path
			mp3.v24+v1 clear picture inplace format-async-path
			mp3.v24+v1 clear pictures-none path-other async-path
			mp3.v24+v1 clear pictures-two path path
			mp3.v24+v1 clear title-long inplace-async path
			mp3.v24+v1 clear title-null path-async async-path
			mp3.v24+v1 clear writeback path-async path
			mp3.v24+v1 custom clear path format-async-path
			mp3.v24+v1 custom-remove clear path-async format-path
			mp3.v24+v1 custom-remove title-null inplace-async format-async-path
			mp3.v24+v1 drop:Id3v1Tag clear span-async path
			mp3.v24+v1 drop:Id3v1Tag title-null path-other path
			mp3.v24+v1 new:Id3v1Tag clear inplace format-async-path
			mp3.v24+v1 new:Id3v1Tag title-null span data
			mp3.v24+v1 new:Id3v2Tag.v3 clear path async-path
			mp3.v24+v1 new:Id3v2Tag.v4 clear path-async path
			mp3.v24+v1 none clear inplace-async format-async-path
			mp3.v24+v1 none title-null span-async format-async-path
			mp3.v24+v1 pictures-none clear inplace-async path
			mp3.v24+v1 pictures-none title-null span-async async-stream
			mp3.v24+v1 pictures-two clear inplace async-path
			mp3.v24+v1 title clear path format-path
			mp3.v24+v1 title title-null inplace format-path
			mp3.v24+v1 title-long clear path-async async-path
			mp3.v24+v1 title-long title-null inplace-async async-path
			mp3.v24+v1 title-null clear path-other path
			mp3.v24+v1 title-null custom-remove inplace format-path
			mp3.v24+v1 title-null drop:Id3v1Tag span-async async-path
			mp3.v24+v1 title-null drop:Id3v2Tag path-async format-async-path
			mp3.v24+v1 title-null new:Id3v1Tag inplace-async format-path
			mp3.v24+v1 title-null new:Id3v2Tag.v4 inplace async-path
			mp3.v24+v1 title-null none path-async format-path
			mp3.v24+v1 title-null performers path-other async-path
			mp3.v24+v1 title-null picture span-async format-path
			mp3.v24+v1 title-null pictures-none path-async path
			mp3.v24+v1 title-null pictures-two inplace-async format-async-path
			mp3.v24+v1 title-null title-long inplace path
			mp3.v24+v1 title-null title-null path path
			mp3.v24+v1 title-null writeback path format-async-path
			mp3.v24+v1 writeback clear path-other async-path
			mp3.v24+v1 writeback title-null path format-path
			mpg clear clear span path
			mpg clear custom-remove inplace-async format-async-path
			mpg clear drop:Id3v1Tag inplace async-path
			mpg clear drop:Id3v2Tag path-other format-async-path
			mpg clear new:Id3v1Tag path format-path
			mpg clear new:Id3v2Tag.v4 inplace-async async-path
			mpg clear none path-other format-path
			mpg clear performers span format-path
			mpg clear picture inplace format-async-path
			mpg clear pictures-none path-other async-path
			mpg clear pictures-two path path
			mpg clear title-long inplace-async path
			mpg clear title-null path-async async-path
			mpg clear writeback path-async path
			mpg custom clear path format-async-path
			mpg custom-remove clear path-async format-path
			mpg custom-remove title-null inplace-async format-async-path
			mpg drop:Id3v1Tag clear span-async path
			mpg drop:Id3v1Tag title-null path-other path
			mpg new:Id3v1Tag clear inplace format-async-path
			mpg new:Id3v2Tag.v3 clear path async-path
			mpg new:Id3v2Tag.v4 clear path-async path
			mpg none clear inplace-async format-async-path
			mpg none title-null span-async format-async-path
			mpg pictures-none clear inplace-async path
			mpg pictures-none title-null span-async async-stream
			mpg pictures-two clear inplace async-path
			mpg title clear path format-path
			mpg title title-null inplace format-path
			mpg title-long clear path-async async-path
			mpg title-long title-null inplace-async async-path
			mpg title-null clear path-other path
			mpg title-null custom-remove inplace format-path
			mpg title-null drop:Id3v1Tag span-async async-path
			mpg title-null drop:Id3v2Tag path-async format-async-path
			mpg title-null new:Id3v1Tag inplace-async format-path
			mpg title-null new:Id3v2Tag.v4 inplace async-path
			mpg title-null none path-async format-path
			mpg title-null performers path-other async-path
			mpg title-null picture span-async format-path
			mpg title-null pictures-none path-async path
			mpg title-null pictures-two inplace-async format-async-path
			mpg title-null title-long inplace path
			mpg title-null title-null path path
			mpg title-null writeback path format-async-path
			mpg writeback clear path-other async-path
			mpg writeback title-null path format-path
			mpg.bare custom clear path format-async-path
			mpg.bare custom custom-remove span async-path
			mpg.bare picture pictures-none span format-path
			mpg.bare pictures-two clear inplace async-path
			mpg.bare pictures-two pictures-none span-async async-path
			mpg.bare title clear path format-path
			mpg.bare title title-null inplace format-path
			mpg.bare title-long clear path-async async-path
			mpg.bare title-long title-null inplace-async async-path
			
			aac clear new:Id3v1Tag span-async stream
			aac clear new:Id3v2Tag.v4 span data
			aac clear performers span stream
			aac new:Id3v2Tag.v4 clear span stream
			aac performers clear span data
			aac picture clear span-async noseek
			aac title-null custom span async-stream
			aac title-null new:Id3v1Tag span stream
			aac.ape new:Id3v2Tag.v4 clear span stream
			aac.bare performers clear span data
			aac.bare picture clear span-async noseek
			mp3.bare performers clear span data
			mp3.bare picture clear span-async noseek
			mp3.v23 clear custom span-async noseek
			mp3.v23 clear new:Id3v2Tag.v3 span-async stream
			mp3.v23 clear title span-async data
			mp3.v23 new:Id3v1Tag title-null span data
			mp3.v23 performers clear span data
			mp3.v23 picture clear span-async noseek
			mp3.v23 title-null custom span async-stream
			mp3.v23 title-null new:Id3v2Tag.v3 span stream
			mp3.v23 title-null title span data
			mp3.v24 clear custom span-async noseek
			mp3.v24 clear new:Id3v2Tag.v3 span-async stream
			mp3.v24 clear title span-async data
			mp3.v24 new:Id3v1Tag title-null span data
			mp3.v24 performers clear span data
			mp3.v24 picture clear span-async noseek
			mp3.v24 title-null custom span async-stream
			mp3.v24 title-null new:Id3v2Tag.v3 span stream
			mp3.v24 title-null title span data
			mp3.v24+v1 clear custom span-async noseek
			mp3.v24+v1 clear new:Id3v2Tag.v3 span-async stream
			mp3.v24+v1 clear title span-async data
			mp3.v24+v1 performers clear span data
			mp3.v24+v1 picture clear span-async noseek
			mp3.v24+v1 title-null custom span async-stream
			mp3.v24+v1 title-null new:Id3v2Tag.v3 span stream
			mp3.v24+v1 title-null title span data
			mpg clear custom span-async noseek
			mpg clear new:Id3v2Tag.v3 span-async stream
			mpg clear title span-async data
			mpg new:Id3v1Tag title-null span data
			mpg performers clear span data
			mpg picture clear span-async noseek
			mpg title-null custom span async-stream
			mpg title-null new:Id3v2Tag.v3 span stream
			mpg title-null title span data
			mpg.bare performers clear span data
			mpg.bare picture clear span-async noseek
""");
		Add ("SaveAfterSave.269.assigned", """
			aac.bare new:Id3v2Tag.v3 clear path-other async-path
			dff.bare new:Id3v2Tag.v3 clear inplace async-path
			dff.bare new:Id3v2Tag.v4 clear inplace-async path
			dsf.bare new:Id3v2Tag.v3 clear inplace async-path
			dsf.bare new:Id3v2Tag.v4 clear inplace-async path
			mp3.bare new:Id3v2Tag.v3 clear path async-path
			mp3.bare new:Id3v2Tag.v4 clear path-async path
			mpg.bare new:Id3v2Tag.v3 clear path async-path
			mpg.bare new:Id3v2Tag.v4 clear path-async path
			aac.bare new:Id3v2Tag.v4 clear span stream
		""");
		Add ("SaveAfterSave.280.missaved", """
			ape clear performers span async-stream
			ape title-null custom span async-stream
			mpc clear performers span async-stream
			mpc title-null custom span async-stream
			mpc.sv7 clear performers span async-stream
			mpc.sv7 title-null custom span async-stream
			png performers title-long path-async skip-stream
			wav.id3v23 title-null title-long path noseek
			wav.info title-null title-long path noseek
			wma.bare custom title path-async data
			wv clear performers span async-stream
			wv title-null custom span async-stream
			wv.riff clear performers span async-stream
			wv.riff title-null custom span async-stream
			""");
		Add ("SaveAfterSave.280.refused", """
			aa clear performers span async-stream
			aa performers clear span data
			aa performers custom span-async stream
			aa title pictures-two span-async async-stream
			aa title-long custom-remove span-async data
			aa title-null custom span async-stream
			aa.bare performers clear span data
			aa.bare performers custom span-async stream
			aa.bare title pictures-two span-async async-stream
			aa.bare title-long custom-remove span-async data
			aac custom new:ApeTag span-async async-stream
			aac custom title-long span async-stream
			aac drop:Id3v2Tag custom-remove span-async stream
			aac drop:Id3v2Tag drop:ApeTag span data
			aac drop:Id3v2Tag title-long span-async async-stream
			aac new:ApeTag new:Id3v2Tag.v3 span stream
			aac new:ApeTag none span-async noseek
			aac new:ApeTag pictures-none span-async async-stream
			aac new:Id3v1Tag custom-remove span async-stream
			aac new:Id3v1Tag title-long span noseek
			aac new:Id3v2Tag.v3 drop:ApeTag span-async noseek
			aac new:Id3v2Tag.v3 picture span-async data
			aac new:Id3v2Tag.v4 performers span async-stream
			aac performers custom span-async stream
			aac performers new:Id3v2Tag.v4 span noseek
			aac picture new:Id3v2Tag.v4 span-async async-stream
			aac picture none span noseek
			aac pictures-two none span-async async-stream
			aac pictures-two writeback span stream
			aac title drop:Id3v2Tag span data
			aac title new:ApeTag span-async stream
			aac title pictures-two span-async async-stream
			aac title-long custom-remove span-async data
			aac title-long drop:Id3v2Tag span-async noseek
			aac.ape clear new:Id3v1Tag span-async stream
			aac.ape clear new:Id3v2Tag.v4 span data
			aac.ape clear performers span stream
			aac.ape custom new:ApeTag span-async async-stream
			aac.ape custom title-long span async-stream
			aac.ape drop:ApeTag new:Id3v2Tag.v4 span-async noseek
			aac.ape drop:ApeTag none span data
			aac.ape drop:ApeTag pictures-none span noseek
			aac.ape new:ApeTag new:Id3v2Tag.v3 span stream
			aac.ape new:ApeTag none span-async noseek
			aac.ape new:ApeTag pictures-none span-async async-stream
			aac.ape new:Id3v1Tag custom-remove span async-stream
			aac.ape new:Id3v1Tag title-long span noseek
			aac.ape new:Id3v2Tag.v3 drop:ApeTag span-async noseek
			aac.ape new:Id3v2Tag.v3 picture span-async data
			aac.ape new:Id3v2Tag.v4 performers span async-stream
			aac.ape performers clear span data
			aac.ape performers custom span-async stream
			aac.ape performers new:Id3v2Tag.v4 span noseek
			aac.ape picture clear span-async noseek
			aac.ape picture new:Id3v2Tag.v4 span-async async-stream
			aac.ape picture none span noseek
			aac.ape pictures-two none span-async async-stream
			aac.ape pictures-two writeback span stream
			aac.ape title drop:Id3v2Tag span data
			aac.ape title new:ApeTag span-async stream
			aac.ape title pictures-two span-async async-stream
			aac.ape title-long custom-remove span-async data
			aac.ape title-long drop:Id3v2Tag span-async noseek
			aac.ape title-null custom span async-stream
			aac.ape title-null new:Id3v1Tag span stream
			aac.bare custom new:ApeTag span-async async-stream
			aac.bare custom title-long span async-stream
			aac.bare new:ApeTag new:Id3v2Tag.v3 span stream
			aac.bare new:ApeTag none span-async noseek
			aac.bare new:ApeTag pictures-none span-async async-stream
			aac.bare new:Id3v1Tag custom-remove span async-stream
			aac.bare new:Id3v1Tag title-long span noseek
			aac.bare new:Id3v2Tag.v3 drop:ApeTag span-async noseek
			aac.bare new:Id3v2Tag.v3 picture span-async data
			aac.bare new:Id3v2Tag.v4 performers span async-stream
			aac.bare performers custom span-async stream
			aac.bare performers new:Id3v2Tag.v4 span noseek
			aac.bare picture new:Id3v2Tag.v4 span-async async-stream
			aac.bare picture none span noseek
			aac.bare pictures-two none span-async async-stream
			aac.bare pictures-two writeback span stream
			aac.bare title drop:Id3v2Tag span data
			aac.bare title new:ApeTag span-async stream
			aac.bare title pictures-two span-async async-stream
			aac.bare title-long custom-remove span-async data
			aac.bare title-long drop:Id3v2Tag span-async noseek
			flac clear performers span data
			flac clear title span-async stream
			flac custom new:VorbisComment span-async async-stream
			flac custom pictures-two span-async stream
			flac custom-remove title-long span-async data
			flac drop:VorbisComment clear span-async async-stream
			flac drop:VorbisComment performers span-async noseek
			flac new:VorbisComment title-null span stream
			flac none new:VorbisComment span async-stream
			flac none pictures-two span noseek
			flac performers clear span data
			flac performers custom span-async stream
			flac picture clear span-async noseek
			flac picture performers span-async async-stream
			flac pictures-none new:VorbisComment span noseek
			flac pictures-none pictures-two span async-stream
			flac pictures-two writeback span stream
			flac title new:VorbisComment span-async stream
			flac title pictures-two span-async async-stream
			flac title-long custom-remove span-async data
			flac title-null custom span async-stream
			flac title-null title span stream
			flac writeback custom span stream
			flac writeback title span async-stream
			flac.bare clear performers span data
			flac.bare clear title span-async stream
			flac.bare custom new:VorbisComment span-async async-stream
			flac.bare custom pictures-two span-async stream
			flac.bare custom-remove title-long span-async data
			flac.bare drop:VorbisComment clear span-async async-stream
			flac.bare drop:VorbisComment performers span-async noseek
			flac.bare new:VorbisComment title-null span stream
			flac.bare none new:VorbisComment span async-stream
			flac.bare none pictures-two span noseek
			flac.bare performers clear span data
			flac.bare performers custom span-async stream
			flac.bare picture clear span-async noseek
			flac.bare picture performers span-async async-stream
			flac.bare pictures-none new:VorbisComment span noseek
			flac.bare pictures-none pictures-two span async-stream
			flac.bare pictures-two writeback span stream
			flac.bare title new:VorbisComment span-async stream
			flac.bare title pictures-two span-async async-stream
			flac.bare title-long custom-remove span-async data
			flac.bare title-null custom span async-stream
			flac.bare title-null title span stream
			flac.bare writeback custom span stream
			flac.bare writeback title span async-stream
			flac.picture clear performers span data
			flac.picture clear title span-async stream
			flac.picture custom new:VorbisComment span-async async-stream
			flac.picture custom pictures-two span-async stream
			flac.picture custom-remove title-long span-async data
			flac.picture drop:VorbisComment clear span-async async-stream
			flac.picture drop:VorbisComment performers span-async noseek
			flac.picture new:VorbisComment title-null span stream
			flac.picture none new:VorbisComment span async-stream
			flac.picture none pictures-two span noseek
			flac.picture performers clear span data
			flac.picture performers custom span-async stream
			flac.picture picture clear span-async noseek
			flac.picture picture performers span-async async-stream
			flac.picture pictures-none new:VorbisComment span noseek
			flac.picture pictures-none pictures-two span async-stream
			flac.picture pictures-two writeback span stream
			flac.picture title new:VorbisComment span-async stream
			flac.picture title pictures-two span-async async-stream
			flac.picture title-long custom-remove span-async data
			flac.picture title-null custom span async-stream
			flac.picture title-null title span stream
			flac.picture writeback custom span stream
			flac.picture writeback title span async-stream
			mp3.bare custom new:Id3v1Tag span-async async-stream
			mp3.bare custom pictures-two span-async data
			mp3.bare new:Id3v1Tag none span-async stream
			mp3.bare new:Id3v1Tag title-null span data
			mp3.bare new:Id3v1Tag writeback span noseek
			mp3.bare new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mp3.bare new:Id3v2Tag.v3 title-long span stream
			mp3.bare new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mp3.bare new:Id3v2Tag.v4 picture span noseek
			mp3.bare performers custom span-async stream
			mp3.bare performers title span-async noseek
			mp3.bare picture none span stream
			mp3.bare pictures-two title-null span noseek
			mp3.bare pictures-two writeback span stream
			mp3.bare title new:Id3v1Tag span-async stream
			mp3.bare title new:Id3v2Tag.v4 span data
			mp3.bare title pictures-two span-async async-stream
			mp3.bare title-long custom-remove span-async data
			mp3.bare title-long new:Id3v2Tag.v4 span-async noseek
			mp3.v1 drop:Id3v1Tag none span async-stream
			mp3.v1 drop:Id3v1Tag pictures-none span stream
			mp3.v1 new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mp3.v1 new:Id3v2Tag.v3 title-long span stream
			mp3.v1 new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mp3.v1 new:Id3v2Tag.v4 picture span noseek
			mp3.v23 custom new:Id3v1Tag span-async async-stream
			mp3.v23 custom pictures-two span-async data
			mp3.v23 drop:Id3v2Tag title-null span-async noseek
			mp3.v23 drop:Id3v2Tag writeback span-async async-stream
			mp3.v23 new:Id3v1Tag none span-async stream
			mp3.v23 new:Id3v1Tag writeback span noseek
			mp3.v23 new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mp3.v23 new:Id3v2Tag.v3 title-long span stream
			mp3.v23 new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mp3.v23 new:Id3v2Tag.v4 picture span noseek
			mp3.v23 performers custom span-async stream
			mp3.v23 performers title span-async noseek
			mp3.v23 picture none span stream
			mp3.v23 pictures-two title-null span noseek
			mp3.v23 pictures-two writeback span stream
			mp3.v23 title new:Id3v1Tag span-async stream
			mp3.v23 title new:Id3v2Tag.v4 span data
			mp3.v23 title pictures-two span-async async-stream
			mp3.v23 title-long custom-remove span-async data
			mp3.v23 title-long new:Id3v2Tag.v4 span-async noseek
			mp3.v24 custom new:Id3v1Tag span-async async-stream
			mp3.v24 custom pictures-two span-async data
			mp3.v24 drop:Id3v2Tag title-null span-async noseek
			mp3.v24 drop:Id3v2Tag writeback span-async async-stream
			mp3.v24 new:Id3v1Tag none span-async stream
			mp3.v24 new:Id3v1Tag writeback span noseek
			mp3.v24 new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mp3.v24 new:Id3v2Tag.v3 title-long span stream
			mp3.v24 new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mp3.v24 new:Id3v2Tag.v4 picture span noseek
			mp3.v24 performers custom span-async stream
			mp3.v24 performers title span-async noseek
			mp3.v24 picture none span stream
			mp3.v24 pictures-two title-null span noseek
			mp3.v24 pictures-two writeback span stream
			mp3.v24 title new:Id3v1Tag span-async stream
			mp3.v24 title new:Id3v2Tag.v4 span data
			mp3.v24 title pictures-two span-async async-stream
			mp3.v24 title-long custom-remove span-async data
			mp3.v24 title-long new:Id3v2Tag.v4 span-async noseek
			mp3.v24+v1 custom new:Id3v1Tag span-async async-stream
			mp3.v24+v1 custom pictures-two span-async data
			mp3.v24+v1 drop:Id3v1Tag none span async-stream
			mp3.v24+v1 drop:Id3v1Tag pictures-none span stream
			mp3.v24+v1 drop:Id3v2Tag title-null span-async noseek
			mp3.v24+v1 drop:Id3v2Tag writeback span-async async-stream
			mp3.v24+v1 new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mp3.v24+v1 new:Id3v2Tag.v3 title-long span stream
			mp3.v24+v1 new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mp3.v24+v1 new:Id3v2Tag.v4 picture span noseek
			mp3.v24+v1 performers custom span-async stream
			mp3.v24+v1 performers title span-async noseek
			mp3.v24+v1 picture none span stream
			mp3.v24+v1 pictures-two title-null span noseek
			mp3.v24+v1 pictures-two writeback span stream
			mp3.v24+v1 title new:Id3v1Tag span-async stream
			mp3.v24+v1 title new:Id3v2Tag.v4 span data
			mp3.v24+v1 title pictures-two span-async async-stream
			mp3.v24+v1 title-long custom-remove span-async data
			mp3.v24+v1 title-long new:Id3v2Tag.v4 span-async noseek
			mpg custom new:Id3v1Tag span-async async-stream
			mpg custom pictures-two span-async data
			mpg drop:Id3v2Tag title-null span-async noseek
			mpg drop:Id3v2Tag writeback span-async async-stream
			mpg new:Id3v1Tag none span-async stream
			mpg new:Id3v1Tag writeback span noseek
			mpg new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mpg new:Id3v2Tag.v3 title-long span stream
			mpg new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mpg new:Id3v2Tag.v4 picture span noseek
			mpg performers custom span-async stream
			mpg performers title span-async noseek
			mpg picture none span stream
			mpg pictures-two title-null span noseek
			mpg pictures-two writeback span stream
			mpg title new:Id3v1Tag span-async stream
			mpg title new:Id3v2Tag.v4 span data
			mpg title pictures-two span-async async-stream
			mpg title-long custom-remove span-async data
			mpg title-long new:Id3v2Tag.v4 span-async noseek
			mpg.bare custom new:Id3v1Tag span-async async-stream
			mpg.bare custom pictures-two span-async data
			mpg.bare new:Id3v1Tag none span-async stream
			mpg.bare new:Id3v1Tag title-null span data
			mpg.bare new:Id3v1Tag writeback span noseek
			mpg.bare new:Id3v2Tag.v3 new:Id3v1Tag span-async data
			mpg.bare new:Id3v2Tag.v3 title-long span stream
			mpg.bare new:Id3v2Tag.v4 drop:Id3v1Tag span async-stream
			mpg.bare new:Id3v2Tag.v4 picture span noseek
			mpg.bare performers custom span-async stream
			mpg.bare performers title span-async noseek
			mpg.bare picture none span stream
			mpg.bare pictures-two title-null span noseek
			mpg.bare pictures-two writeback span stream
			mpg.bare title new:Id3v1Tag span-async stream
			mpg.bare title new:Id3v2Tag.v4 span data
			mpg.bare title pictures-two span-async async-stream
			mpg.bare title-long custom-remove span-async data
			mpg.bare title-long new:Id3v2Tag.v4 span-async noseek
			
			aac clear new:Id3v1Tag span-async stream
			aac clear new:Id3v2Tag.v4 span data
			aac clear performers span stream
			aac new:Id3v2Tag.v4 clear span stream
			aac performers clear span data
			aac picture clear span-async noseek
			aac title-null custom span async-stream
			aac title-null new:Id3v1Tag span stream
			aac.ape new:Id3v2Tag.v4 clear span stream
			aac.bare new:Id3v2Tag.v4 clear span stream
			aac.bare performers clear span data
			aac.bare picture clear span-async noseek
			mp3.bare performers clear span data
			mp3.bare picture clear span-async noseek
			mp3.v23 clear custom span-async noseek
			mp3.v23 clear new:Id3v2Tag.v3 span-async stream
			mp3.v23 clear title span-async data
			mp3.v23 new:Id3v1Tag title-null span data
			mp3.v23 performers clear span data
			mp3.v23 picture clear span-async noseek
			mp3.v23 title-null custom span async-stream
			mp3.v23 title-null new:Id3v2Tag.v3 span stream
			mp3.v23 title-null title span data
			mp3.v24 clear custom span-async noseek
			mp3.v24 clear new:Id3v2Tag.v3 span-async stream
			mp3.v24 clear title span-async data
			mp3.v24 new:Id3v1Tag title-null span data
			mp3.v24 performers clear span data
			mp3.v24 picture clear span-async noseek
			mp3.v24 title-null custom span async-stream
			mp3.v24 title-null new:Id3v2Tag.v3 span stream
			mp3.v24 title-null title span data
			mp3.v24+v1 clear custom span-async noseek
			mp3.v24+v1 clear new:Id3v2Tag.v3 span-async stream
			mp3.v24+v1 clear title span-async data
			mp3.v24+v1 performers clear span data
			mp3.v24+v1 picture clear span-async noseek
			mp3.v24+v1 title-null custom span async-stream
			mp3.v24+v1 title-null new:Id3v2Tag.v3 span stream
			mp3.v24+v1 title-null title span data
			mpg clear custom span-async noseek
			mpg clear new:Id3v2Tag.v3 span-async stream
			mpg clear title span-async data
			mpg new:Id3v1Tag title-null span data
			mpg performers clear span data
			mpg picture clear span-async noseek
			mpg title-null custom span async-stream
			mpg title-null new:Id3v2Tag.v3 span stream
			mpg title-null title span data
			mpg.bare performers clear span data
			mpg.bare picture clear span-async noseek
""");
		Add ("SaveAfterSave.282", """
			wma custom performers path format-path
			wma pictures-two performers inplace format-path
			wma.bare custom performers path format-path
			wma.bare picture title-long path format-async-path
			wma.bare pictures-two performers inplace format-path
			wma.bare pictures-two title inplace-async format-async-path
			wma.bare pictures-two title-long path-async format-path
			wma.bare title performers path format-async-path
			wma.bare title-long performers path-async format-path
			""");
		Add ("TwoValues.263.271", """
			aac Id3v2Tag.v3
			aac.ape Id3v2Tag.v3
			aac.bare Id3v2Tag.v3
			aif Id3v2Tag.v3
			aif.id3 Id3v2Tag.v3
			avi Id3v2Tag.v3
			dff Id3v2Tag.v3
			dff.bare Id3v2Tag.v3
			dsf Id3v2Tag.v3
			dsf.bare Id3v2Tag.v3
			mp3.bare Id3v2Tag.v3
			mp3.v1 Id3v2Tag.v3
			mp3.v23 Id3v2Tag
			mp3.v23 Id3v2Tag.v3
			mp3.v24 Id3v2Tag.v3
			mp3.v24+v1 Id3v2Tag.v3
			mpg Id3v2Tag.v3
			mpg.bare Id3v2Tag.v3
			wav Id3v2Tag.v3
			wav.id3v23 Id3v2Tag
			wav.id3v23 Id3v2Tag.v3
			wav.id3v23 view
			wav.info Id3v2Tag.v3
			""");
	}

	/// <summary>The names of the lists.</summary>
	public static IEnumerable<string> Names => ByName.Keys;

	/// <summary>The rows of the list <paramref name="name"/>.</summary>
	public static IReadOnlyCollection<string> Rows (string name) => ByName[name];

	/// <summary>Whether the list <paramref name="name"/> holds the row <paramref name="values"/>.</summary>
	public static bool Lists (string name, IReadOnlyList<string> values) =>
		ByName.TryGetValue (name, out var rows) ? rows.Contains (string.Join (' ', values)) : throw new KeyNotFoundException ($"no known-failure row list {name}");

	static void Add (string name, string rows) =>
		ByName[name] = [.. rows.Split ('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
