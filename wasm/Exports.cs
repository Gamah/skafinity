// JS boundary for the web toy — the analog of the old emcc bindings.cpp. This is the ONLY
// web-specific file; MusicGen.cs / VibeCodec.cs are the shared, framework-free core compiled
// straight from ../sbox/Code/Skafinity/Engine. JS (web/engine.js) boots the .NET runtime and calls these.
//
// Marshalling notes:
//   • The live Config crosses the boundary as a flat double[] ("cfg"). JS treats it as an
//     opaque token — only this file knows the layout (see Cfg.To / Cfg.From). That keeps the
//     vibe edits round-tripping through JS without JS needing to understand any field.
//   • PCM / WAV are large, so they stay in wasm memory and are handed out as a MemoryView
//     (zero-copy view; JS .slice()s it off-heap immediately). Small results (cfg, meta, field
//     metadata) use ordinary array/string marshalling.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Skafinity;

Console.WriteLine("skafinity engine ready");

[SupportedOSPlatform("browser")]
public partial class Engine
{
	// Last render kept alive so the MemoryView getters can hand JS a view into it.
	static float[] _left = Array.Empty<float>();
	static float[] _right = Array.Empty<float>();
	static byte[] _wav = Array.Empty<byte>();
	static double _sampleRate;

	static System.Collections.Generic.IReadOnlyList<VibeCodec.Field> Fields( int genre ) => VibeCodec.Fields( genre );

	// ── Generation ──────────────────────────────────────────────────────────────────────
	// Render one full loop for `seed`. Returns the frame count; the channel data is pulled
	// separately via ChannelBytes (kept off the return path because it's multi-MB).
	[JSExport]
	// `progress` is the caller saying it registered skafinity.progress: a call into an import nobody
	// registered is a failed assert that exits the runtime, so the engine only reports when asked.
	internal static int GenerateSong( string seed, [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg,
		bool progress )
	{
		short[] s = MusicGen.GenerateSamples( seed, Cfg.From( cfg ), out int sr, progress ? Progress : null );
		int frames = s.Length / MusicGen.Channels;
		_left = new float[frames];
		_right = new float[frames];
		for ( int i = 0; i < frames; i++ )
		{
			_left[i] = s[i * 2] / 32768f;
			_right[i] = s[i * 2 + 1] / 32768f;
		}
		_sampleRate = sr;
		return frames;
	}

	// The render's progress, 0 to 1, to whatever engine.js registered as skafinity.progress. A
	// worker posts it on while the render is still running: postMessage does not wait for the
	// worker's own event loop.
	[JSImport( "progress", "skafinity" )]
	internal static partial void Progress( double fraction );

	[JSExport]
	internal static double SampleRate() => _sampleRate;

	// 0 = left, anything else = right. Bytes of the float channel; JS reinterprets as Float32.
	[JSExport]
	[return: JSMarshalAs<JSType.MemoryView>]
	internal static Span<byte> ChannelBytes( int channel )
		=> MemoryMarshal.AsBytes( (channel == 0 ? _left : _right).AsSpan() );

	// One voice over a bar range (MusicGen.RenderSolo), into the same buffers GenerateSong
	// fills: read it back with ChannelBytes and SampleRate. Returns the frame count.
	[JSExport]
	internal static int RenderSolo( string seed, [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg,
		string voice, bool dry, int fromBar, int toBar )
	{
		var c = Cfg.From( cfg );
		(_left, _right) = MusicGen.RenderSolo( seed, c, voice, dry, fromBar, toBar );
		_sampleRate = c.SampleRate;
		return _left.Length;
	}

	// Interleaved-stereo WAV bytes for download.
	[JSExport]
	internal static int GenerateWav( string seed, [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg )
	{
		short[] s = MusicGen.GenerateSamples( seed, Cfg.From( cfg ), out int sr, Progress );
		_wav = MusicGen.WavFromSamples( s, MusicGen.Channels, sr );
		return _wav.Length;
	}

	[JSExport]
	[return: JSMarshalAs<JSType.MemoryView>]
	internal static Span<byte> WavBytes() => _wav.AsSpan();

	// ── Config / vibe ───────────────────────────────────────────────────────────────────
	[JSExport]
	[return: JSMarshalAs<JSType.Array<JSType.Number>>]
	internal static double[] DefaultConfig() => Cfg.To( new MusicGen.Config() );

	[JSExport]
	internal static int ConfigSize() => Cfg.Size;

	// Seconds of ring-out every song reserves past its last bar. The page fades over THIS (see
	// app.js): a longer crossfade overlaps two songs' music rather than their tails.
	[JSExport]
	internal static double RingOutSeconds() => MusicGen.RingOutSeconds;

	[JSExport]
	internal static string EncodeVibe( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg )
		=> VibeCodec.Encode( Cfg.From( cfg ) );

	[JSExport]
	[return: JSMarshalAs<JSType.Array<JSType.Number>>]
	internal static double[] DecodeVibe( string vibe, [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg )
	{
		var c = Cfg.From( cfg );
		VibeCodec.Apply( vibe, c );
		return Cfg.To( c );
	}

	[JSExport]
	internal static bool IsVibe( string s ) => VibeCodec.IsVibe( s );

	[JSExport]
	internal static int VibeLength() => VibeCodec.VibeLength;

	// ── The seed string ───────────────────────────────────────────────────────────────────
	// Parsing lives in the ENGINE (SeedCodec), not in JS, because a seed is what two people have
	// to agree about and two parsers would eventually disagree. JS gets the result, including the
	// sentence to show when the answer is "that is not a seed".

	/// <summary>Parse a seed. Returns <c>[error, tag, n, genre, vibe]</c> as strings — error is ""
	/// on success and the only field to check; genre is "-1" when the seed leaves it to roll, and
	/// vibe is "" for the same reason. Strings rather than a struct because that is what crosses
	/// this boundary without a marshaller.</summary>
	[JSExport]
	internal static string[] ParseSeed( string seed )
	{
		if ( !SeedCodec.TryParse( seed, out var s, out var error ) )
			return new[] { error, "", "0", "-1", "" };
		return new[] { "", s.Tag ?? "", s.N.ToString(), s.Genre.ToString(), s.Vibe ?? "" };
	}

	/// <summary>The canonical string for a seed. <paramref name="genre"/> &lt; 0 and an empty
	/// <paramref name="vibe"/> mean "left to roll" and are simply not written down.</summary>
	[JSExport]
	internal static string FormatSeed( string tag, int n, int genre, string vibe )
		=> SeedCodec.Format( new SeedCodec.Seed
		{
			Tag = tag ?? "", N = n,
			Genre = genre < 0 ? SeedCodec.RolledGenre : genre,
			Vibe = string.IsNullOrEmpty( vibe ) ? null : vibe,
		} );

	/// <summary>The PRNG stream song <paramref name="n"/> is composed from.</summary>
	[JSExport]
	internal static string SongSeed( string tag, int n ) => SeedCodec.SongSeed( tag, n );

	// ── Genre ───────────────────────────────────────────────────────────────────────────
	[JSExport]
	internal static int GenreCount() => VibeCodec.GenreCount;

	[JSExport]
	internal static string GenreName( int i ) => VibeCodec.Genres[Math.Clamp( i, 0, VibeCodec.GenreCount - 1 )];

	[JSExport]
	internal static int GetGenre( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg ) => Cfg.From( cfg ).Genre;

	[JSExport]
	[return: JSMarshalAs<JSType.Array<JSType.Number>>]
	internal static double[] SetGenre( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg, int genre )
	{
		var c = Cfg.From( cfg );
		c.Genre = Math.Clamp( genre, 0, VibeCodec.GenreCount - 1 );
		return Cfg.To( c );
	}

	// ── Reroll ────────────────────────────────────────────────────────────────────────────
	// What "reroll" means lives in the engine (VibeCodec.RollVibe / SeedCodec.RollVibeFor), so the
	// web and the s&box player cannot answer it differently. A roll produces a STRING: a rolled
	// vibe is an ordinary vibe, so the UI can pin it into a seed without a second code path.

	/// <summary>Roll a throwaway vibe (the 🎲 button) off the runtime's own RNG. Not reproducible,
	/// and not meant to be.</summary>
	[JSExport]
	internal static string RollVibe()
	{
		var rng = new Random();
		return VibeCodec.RollVibe( () => (float)rng.NextDouble() );
	}

	/// <summary>Roll song <paramref name="n"/>'s vibe from <paramref name="tag"/> — the shuffle
	/// line. Deterministic, so the whole sequence is reproducible from the seed alone: it
	/// survives a reload, matches on every machine, and stepping back replays exactly what was
	/// heard without the page having to remember it.</summary>
	[JSExport]
	internal static string RollVibeFor( string tag, int n ) => SeedCodec.RollVibeFor( tag, n );

	/// <summary>Song <paramref name="n"/>'s rolled genre — its own stream, so pinning the vibe
	/// does not change which genres a station plays.</summary>
	[JSExport]
	internal static int RollGenreFor( string tag, int n ) => SeedCodec.RollGenreFor( tag, n );

	/// <summary>The station at position <paramref name="p"/> of a shuffled line (see
	/// <see cref="SeedCodec.RollTagFor"/>) — derived, so Prev still works and a reload does not
	/// lose where it had got to.</summary>
	[JSExport]
	internal static string RollTagFor( string root, int p ) => SeedCodec.RollTagFor( root, p );

	// ── Vibe fields (per genre) ───────────────────────────────────────────────────────────
	[JSExport]
	internal static int VibeFieldCount( int genre ) => Fields( genre ).Count;

	/// <summary>Discrete levels each knob quantises to (one base-36 char per knob). The UI
	/// uses this to snap range sliders to the same grid the seed encodes.</summary>
	[JSExport]
	internal static int VibeLevels() => VibeCodec.Levels;


	[JSExport]
	internal static string VibeFieldName( int genre, int i ) => Fields( genre )[i].Name;

	[JSExport]
	internal static double VibeFieldMin( int genre, int i ) => Fields( genre )[i].Min;

	[JSExport]
	internal static double VibeFieldMax( int genre, int i ) => Fields( genre )[i].Max;

	[JSExport]
	internal static bool VibeFieldIsInt( int genre, int i ) => Fields( genre )[i].Int;

	[JSExport]
	internal static string VibeFieldVoice( int genre, int i ) => Fields( genre )[i].Voice ?? "";

	[JSExport]
	internal static int VibeFieldColumn( int genre, int i ) => Fields( genre )[i].Column;

	[JSExport]
	[return: JSMarshalAs<JSType.Array<JSType.String>>]
	internal static string[] VibeFieldChoices( int genre, int i ) => Fields( genre )[i].Choices ?? Array.Empty<string>();

	[JSExport]
	[return: JSMarshalAs<JSType.Array<JSType.Number>>]
	internal static double[] SetVibeField( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg, int i, double norm )
	{
		var c = Cfg.From( cfg );
		Fields( c.Genre )[i].SetNorm( c, (float)norm );
		return Cfg.To( c );
	}

	[JSExport]
	internal static double GetVibeNorm( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg, int i )
	{
		var c = Cfg.From( cfg );
		return Fields( c.Genre )[i].GetNorm( c );
	}

	[JSExport]
	internal static string VibeDisplay( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg, int i )
	{
		var c = Cfg.From( cfg );
		return Fields( c.Genre )[i].Display( c );
	}

	// ── Advanced / tuning-only fields (NOT vibe sliders) ──────────────────────────────────
	// The baseline-mix knobs (VibeCodec.AdvancedFields). Surfaced by NAME so the web host can
	// overlay a config.json onto DefaultConfig without a rebuild; names match Config 1:1.
	[JSExport]
	internal static int AdvancedFieldCount() => VibeCodec.AdvancedFields.Length;

	[JSExport]
	internal static string AdvancedFieldName( int i ) => VibeCodec.AdvancedFields[i].Name;

	[JSExport]
	internal static double AdvancedFieldMin( int i ) => VibeCodec.AdvancedFields[i].Min;

	[JSExport]
	internal static double AdvancedFieldMax( int i ) => VibeCodec.AdvancedFields[i].Max;


	[JSExport]
	internal static double GetAdvancedField( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg, int i )
		=> VibeCodec.AdvancedFields[i].Get( Cfg.From( cfg ) );

	// Set advanced field `i` to a RAW value (not normalized), clamped to its range. Returns the
	// new cfg. Unknown names are simply not called by the host, so no error path is needed here.
	[JSExport]
	[return: JSMarshalAs<JSType.Array<JSType.Number>>]
	internal static double[] SetAdvancedField( [JSMarshalAs<JSType.Array<JSType.Number>>] double[] cfg, int i, double raw )
	{
		var c = Cfg.From( cfg );
		var f = VibeCodec.AdvancedFields[i];
		f.Set( c, (float)Math.Clamp( raw, f.Min, f.Max ) );
		return Cfg.To( c );
	}
}

// Flat double[] <-> MusicGen.Config. The order is internal (JS never reads individual
// entries) but must stay self-consistent between To and From. Covers every Config field so
// a vibe edit made on one side is fully preserved across the boundary.
static class Cfg
{
	public const int Size = 95;

	public static double[] To( MusicGen.Config c ) => new double[]
	{
		c.SampleRate,
		c.BassVol, c.SkankVol, c.OrganVol, c.MelodyVol, c.HornVol,
		c.KickVol, c.SnareVol, c.TomVol, c.HatVol, c.CrashVol, c.DrumVol,
		c.Detune, c.BassCutoff, c.SkankCutoff, c.SkankHighpass, c.SkankChop,
		c.LeadCutoff, c.OrganCutoff, c.OrganVibrato, c.HornCutoff,
		c.BassDrive, c.SkankDrive, c.MelodyDrive, c.HornDrive, c.MasterDrive, c.MasterPeak,
		c.OctavePopChance, c.OrganBubbleChance, c.KickSyncChance, c.GhostSnareChance,
		c.FillChance, c.DrumBusy, c.TripletChance, c.BassTriplets,
		c.MelodyRestChance, c.MelodyLeapChance, c.MelodyVibrato, c.PanAmount,
		c.TrumpetWeight, c.SaxWeight, c.OrganWeight, c.TromboneWeight, c.ForceInstrument,
		c.HornSectionChance, c.HornDensity,
		// genre + drum tone/drive + rock instruments (appended)
		c.Genre, c.DrumTone, c.DrumDrive,
		c.KeysVol, c.KeysCutoff, c.KeysDrive, c.KeysChug,
		c.LeadGtrVol, c.LeadGtrCutoff, c.LeadGtrDrive, c.LeadGtrBend,
		c.RhythmGtrVol, c.RhythmGtrCutoff, c.RhythmGtrDrive, c.RhythmGtrChug,
		c.MasterReverb,
		// advanced peak-balance / level tuning (not vibe knobs; see VibeCodec.AdvancedFields)
		c.KitPresence,
		c.KickBalance, c.SnareBalance, c.TomBalance, c.HatBalance, c.RideBalance, c.CrashBalance,
		c.BassBalance, c.SkankBalance, c.OrganBalance, c.MelodyBalance, c.HornBalance,
		c.KeysBalance, c.RhythmGtrBalance, c.LeadGtrBalance,
		// stereo double-tracking / width (see VibeCodec.AdvancedFields)
		c.DoubleTrack, c.WidthBacking, c.WidthLead, c.WidthDetune,
		c.WidthDelayMs, c.WidthJitterMs, c.WidthAmpVar, c.WidthCutoffVar,
		// how far each genre's own mix profile is taken (see GenreProfile.Mix)
		c.GenreMix,
		// each voice's reverb send (the ROOM knobs)
		c.DrumRoom, c.SkankRoom, c.OrganRoom, c.MelodyRoom, c.HornRoom, c.KeysRoom, c.RhythmGtrRoom, c.LeadGtrRoom,
		c.MasterLoudness,
	};

	public static MusicGen.Config From( double[] a )
	{
		var c = new MusicGen.Config();
		if ( a == null || a.Length < Size ) return c;
		int i = 0;
		c.SampleRate = (int)a[i++];
		c.BassVol = (float)a[i++]; c.SkankVol = (float)a[i++]; c.OrganVol = (float)a[i++]; c.MelodyVol = (float)a[i++]; c.HornVol = (float)a[i++];
		c.KickVol = (float)a[i++]; c.SnareVol = (float)a[i++]; c.TomVol = (float)a[i++]; c.HatVol = (float)a[i++]; c.CrashVol = (float)a[i++]; c.DrumVol = (float)a[i++];
		c.Detune = (float)a[i++]; c.BassCutoff = (float)a[i++]; c.SkankCutoff = (float)a[i++]; c.SkankHighpass = (float)a[i++]; c.SkankChop = (float)a[i++];
		c.LeadCutoff = (float)a[i++]; c.OrganCutoff = (float)a[i++]; c.OrganVibrato = (float)a[i++]; c.HornCutoff = (float)a[i++];
		c.BassDrive = (float)a[i++]; c.SkankDrive = (float)a[i++]; c.MelodyDrive = (float)a[i++]; c.HornDrive = (float)a[i++]; c.MasterDrive = (float)a[i++]; c.MasterPeak = (float)a[i++];
		c.OctavePopChance = (float)a[i++]; c.OrganBubbleChance = (float)a[i++]; c.KickSyncChance = (float)a[i++]; c.GhostSnareChance = (float)a[i++];
		c.FillChance = (float)a[i++]; c.DrumBusy = (float)a[i++]; c.TripletChance = (float)a[i++]; c.BassTriplets = (float)a[i++];
		c.MelodyRestChance = (float)a[i++]; c.MelodyLeapChance = (float)a[i++]; c.MelodyVibrato = (float)a[i++]; c.PanAmount = (float)a[i++];
		c.TrumpetWeight = (float)a[i++]; c.SaxWeight = (float)a[i++]; c.OrganWeight = (float)a[i++]; c.TromboneWeight = (float)a[i++]; c.ForceInstrument = (int)a[i++];
		c.HornSectionChance = (float)a[i++]; c.HornDensity = (float)a[i++];
		c.Genre = (int)a[i++]; c.DrumTone = (float)a[i++]; c.DrumDrive = (float)a[i++];
		c.KeysVol = (float)a[i++]; c.KeysCutoff = (float)a[i++]; c.KeysDrive = (float)a[i++]; c.KeysChug = (float)a[i++];
		c.LeadGtrVol = (float)a[i++]; c.LeadGtrCutoff = (float)a[i++]; c.LeadGtrDrive = (float)a[i++]; c.LeadGtrBend = (float)a[i++];
		c.RhythmGtrVol = (float)a[i++]; c.RhythmGtrCutoff = (float)a[i++]; c.RhythmGtrDrive = (float)a[i++]; c.RhythmGtrChug = (float)a[i++];
		c.MasterReverb = (float)a[i++];
		c.KitPresence = (float)a[i++];
		c.KickBalance = (float)a[i++]; c.SnareBalance = (float)a[i++]; c.TomBalance = (float)a[i++]; c.HatBalance = (float)a[i++]; c.RideBalance = (float)a[i++]; c.CrashBalance = (float)a[i++];
		c.BassBalance = (float)a[i++]; c.SkankBalance = (float)a[i++]; c.OrganBalance = (float)a[i++]; c.MelodyBalance = (float)a[i++]; c.HornBalance = (float)a[i++];
		c.KeysBalance = (float)a[i++]; c.RhythmGtrBalance = (float)a[i++]; c.LeadGtrBalance = (float)a[i++];
		c.DoubleTrack = (float)a[i++]; c.WidthBacking = (float)a[i++]; c.WidthLead = (float)a[i++]; c.WidthDetune = (float)a[i++];
		c.WidthDelayMs = (float)a[i++]; c.WidthJitterMs = (float)a[i++]; c.WidthAmpVar = (float)a[i++]; c.WidthCutoffVar = (float)a[i++];
		c.GenreMix = (float)a[i++];
		c.DrumRoom = (float)a[i++]; c.SkankRoom = (float)a[i++]; c.OrganRoom = (float)a[i++]; c.MelodyRoom = (float)a[i++];
		c.HornRoom = (float)a[i++]; c.KeysRoom = (float)a[i++]; c.RhythmGtrRoom = (float)a[i++]; c.LeadGtrRoom = (float)a[i++];
		c.MasterLoudness = (float)a[i++];
		return c;
	}
}
