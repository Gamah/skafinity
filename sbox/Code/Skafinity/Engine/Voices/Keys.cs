using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// The keyboard voices: rock's syncopated organ comp, country's honky-tonk piano, pop's pad and
// its sixteenth arpeggio. One voice, four grammars — the figure comes from the genre's table.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	// The keys' timbre, per genre — next to the voice, because it is the sound of an instrument
	// rather than the identity of a genre. Rock drives its organ dirty; country's piano and pop's
	// synth stay clean and bright.
	float KeysDriveFor() => _genre == 2 || _genre == 5
		? 1f + 0.2f * MathF.Max( 1f, _c.KeysDrive )
		: MathF.Max( 1f, _c.KeysDrive );

	/// <summary>Per-genre level of the keys' Patch voice, which only pop's ending chord plays
	/// (measured with `--levels`). Pop's pad is a held chord and pours far more energy into the mix
	/// than country's stabs at the same balance.</summary>
	float KeysLevel() => _genre == 5 ? 0.75f : 1f;

	/// <summary>KeysCutoff's default: pop's synths are voiced at it, and TONE scales their cutoff by
	/// its ratio to this.</summary>
	const float KeysToneRef = 1700f;

	enum KeysModel { Organ, Piano, Pop }

	/// <summary>One genre's keyboard: the instrument, its tone, and its trim on top of
	/// <c>KeysBalance</c> (measured with <c>--levels</c>).</summary>
	struct KeysTone
	{
		public KeysModel Model;
		public float Level;
		public OrganTone Organ;
		public PianoTone Piano;
	}

	static readonly OrganTone RockOrgan = new()
	{
		Drawbars = "688800000", Perc = 0f, PercDecay = 0.2f, Click = 0.5f, HornHz = 0.8f, DrumHz = 0.7f,
	};

	/// <summary>Per genre. Only the genres whose profile has a keys part are heard; the rest
	/// carry the organ so every index is an instrument.</summary>
	static readonly KeysTone[] KeysTones =
	{
		new() { Model = KeysModel.Organ, Level = 1f, Organ = RockOrgan },
		new() { Model = KeysModel.Organ, Level = 0.314f, Organ = RockOrgan },
		new() { Model = KeysModel.Piano, Level = 1.49f, Piano = new() { Detune = 9f, Thump = 0.15f } },
		new() { Model = KeysModel.Organ, Level = 1f, Organ = RockOrgan },
		new() { Model = KeysModel.Organ, Level = 1f, Organ = RockOrgan },
		new() { Model = KeysModel.Pop, Level = 1.36f },
	};

	void EmitKeys( int tick, int durTicks, int midi, float vel, bool ring, int voices, bool arp = false )
		=> EmitKeysAt( _time.TickToSample( tick ), _time.SpanSamples( tick, durTicks ), midi, vel, ring,
			voices, arp );

	/// <summary>As <see cref="EmitKeys"/>, placed in samples: the ending rings past the last tick.</summary>
	void EmitKeysAt( int start, int dur, int midi, float vel, bool ring, int voices, bool arp = false )
	{
		if ( start < 0 || dur <= 0 ) return;
		float freq = Midi( midi );
		var tone = KeysTones[_genre];
		float amp = _c.KeysVol * _c.KeysBalance * tone.Level * _midMul / Math.Max( 1, voices ) * NoteGain( vel );
		// The note is queued as the score's record of it (onsets, --score) with its filter shut:
		// Cutoff 0 holds the patch's low-pass at zero, so RenderEvent sums exact zeros and its
		// envelope ends it within a few samples.
		RenderPatch( start, dur, freq, new Patch { Voices = 1, Amp = amp, Decay = 1e-6 }, mono: true );
		if ( amp <= 0f ) return;

		// The models are not Patch voices, so they are deferred to the render windows (Defer). Not
		// double-tracked: the keys sound their whole voicing at once, and a
		// second detuned take of every chord tone beats like an out-of-tune keyboard.
		// TONE spans 500..8000 Hz; the models take it as a 0..1 brightness on a log scale.
		float bright = Math.Clamp( MathF.Log( _c.KeysCutoff / 500f ) / MathF.Log( 16f ), 0f, 1f );
		int sr = _sr;
		float send = KeysSend, v = Math.Clamp( vel, 0f, 1f );
		switch ( tone.Model )
		{
			case KeysModel.Organ:
			{
				var organ = tone.Organ;
				float drive = KeysDriveFor();
				Defer( start, start + dur + KeysOrgan.Tail( sr ), ( a, b ) => KeysOrgan.Render( Out( send, a, b ), sr,
					start, dur, freq, amp, drive, bright, organ, a, b ) );
				break;
			}
			case KeysModel.Piano:
			{
				var piano = tone.Piano;
				Defer( start, start + dur + KeysPiano.Tail( sr ), ( a, b ) => KeysPiano.Render( Out( send, a, b ), sr,
					start, dur, midi, freq, amp, v, bright, piano, a, b ) );
				break;
			}
			default:
			{
				var pt = arp ? PopTones.Arp[_popArp] : PopTones.Pad[_popPad];
				// PLUCK past halfway turns the held pad into a stab that dies within its own length.
				if ( !arp && !ring ) { pt.Sustain = 0f; pt.Decay = 0.4f * dur / _sr; }
				float cut = _c.KeysCutoff / KeysToneRef;
				uint seed = Seed( start, midi, 0 );
				Defer( start, start + PopSynth.Length( dur, pt, sr ), ( a, b ) => PopSynth.Render( Out( send, a, b ), sr,
					start, dur, freq, amp, v, cut, 0f, 0f, pt, seed ) );
				break;
			}
		}
	}

	// ── Rock keys: the Charleston stab ──
	// Its own syncopation against the guitar's riff, an octave above it, playing the full voicing
	// where the guitar plays a power chord — different notes AND a different rhythm, so the two
	// interlock instead of doubling.
	void RenderKeysStabBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		int kBase = Register( 2 );
		float chug = Math.Clamp( _c.KeysChug, 0f, 1f );
		bool ring = chug < 0.5f;
		foreach ( var h in hits )
		{
			int len = Math.Max( 1, (int)(CompLen( h.SpanTicks, ring ) * Math.Max( 0.25f, 1f - 0.7f * chug )) );
			foreach ( var (t, d) in ChordSegments( h.Tick, len ) )
			{
				var tones = ChordMidis( kBase, chord, t );
				foreach ( var m in tones )
					EmitKeys( t, d, m, h.Vel, ring, tones.Length );
			}
		}
	}

	// ── Country keys: honky-tonk piano ──
	// It answers the backbeat rather than keeping time — short two-handed stabs on 2 and 4, with
	// the root doubled an octave down the way a piano player's left hand does.
	void RenderHonkyTonkBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		int kBase = Register( 2 );
		foreach ( var h in hits )
		{
			int len = Math.Max( 1, (int)(CompLen( h.SpanTicks, false ) * 0.9f) );
			foreach ( var (t, d) in ChordSegments( h.Tick, len ) )
			{
				var tones = ChordMidis( kBase, chord, t );
				foreach ( var m in tones )
					EmitKeys( t, d, m, h.Vel, false, tones.Length + 1 );
				EmitKeys( t, d, tones[0] - 12, h.Vel * 0.8f, false,
					tones.Length + 1 );
			}
		}
	}

	// ── Pop: the pad ──
	// One hit a bar, held. The harmony is a bed here rather than a rhythm part, which is exactly
	// what lets the arp on top be the moving voice.
	void RenderPadBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		int kBase = Register( 2 );
		float pluck = Math.Clamp( _c.KeysChug, 0f, 1f );
		foreach ( var h in hits )
		{
			int len = Math.Max( 1, (int)(h.SpanTicks * Math.Max( 0.2f, 1f - 0.75f * pluck )) );
			foreach ( var (t, d) in ChordSegments( h.Tick, len ) )
			{
				var tones = ChordMidis( kBase, chord, t );
				foreach ( var m in tones )
					EmitKeys( t, d, m, h.Vel * 0.85f * _compTrim, pluck < 0.5f,
						tones.Length );
			}
		}
	}

	// ── Pop: the sixteenth arp ──
	// Single tones climbing the voicing, so an add9 arp reaches the 9th without the figure
	// knowing what a 9th is (the cell names a voice index; the song's voicing says what that is).
	void RenderArpBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		int kBase = Register( 2 );
		foreach ( var h in hits )
		{
			if ( !CompFigure.IsTone( h.Value ) ) continue;
			int len = Math.Max( 1, (int)(h.SpanTicks * 0.9f) );
			EmitKeys( h.Tick, len,
				ChordToneMidi( kBase, chord, CompFigure.ToneIndex( h.Value ), h.Tick ),
				h.Vel * 0.7f, false, 1, arp: true );
		}
	}
}
