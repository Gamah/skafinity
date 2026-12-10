using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// Bass — the genre's own line, from the genre's own library, through the genre's own voice.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	// The bass INSTRUMENT per genre, and how it is played: electric fingerstyle, an upright's
	// pizz, a pick through a driven amp. Null is the synth bass, which stays a subtractive patch
	// because that is what the instrument is. The line's REGISTER is not here: it comes out of
	// the pattern's own octave cells, which is where a bass player's register decisions live.
	BassString? BassInstrument() => _genre switch
	{
		//                         pluck edge  soft  pickup t60  t60k  tone   q     body drive click ms
		0 => new BassString( 0.20f, 1.2f, 2.5f, 0.24f, 8.0f, 0.70f, 1400f, 0.8f, 0f, 1.2f, 0f, 0f ),     // ska: fingers over the neck, rolled off, round
		1 => new BassString( 0.11f, 0.4f, 2.0f, 0.24f, 7.0f, 1.30f, 1800f, 1.1f, 0f, 1.5f, 0f, 0f ),     // rock: fingers near the bridge, a split-coil pickup
		2 => new BassString( 0.25f, 1.0f, 2.0f, 0f, 2.4f, 0.80f, 1500f, 0.6f, 65f, 1.0f, 0.3f, 25f ),    // country: upright pizz
		3 => new BassString( 0.08f, 0.15f, 0.4f, 0.20f, 6.0f, 1.40f, 3500f, 1.3f, 0f, 4.0f, 0.3f, 2.5f ),  // metal: pick, driven amp
		4 => new BassString( 0.10f, 0.25f, 0.6f, 0.20f, 5.0f, 1.20f, 3000f, 1.2f, 0f, 2.5f, 0.2f, 2.5f ),  // punk: pick, clanky
		_ => null,                                                                                  // pop: synth
	};

	// Level is part of the tone for a real reason: a short, tight note carries far less energy
	// than a held legato one, and a driven amp compresses, so one global BassBalance cannot put
	// every genre's bass at the same place against the kit. Measured with `--levels`; re-measure
	// after changing a bass pattern, its sustain or its instrument.
	float BassLevel() => _genre switch
	{
		0 => 1.73f, 1 => 2.05f, 2 => 1.52f, 3 => 3.03f, 4 => 2.01f, _ => 0.96f,
	};

	// The vibe's BASS TONE and DRIVE knobs, as multipliers on the instrument's own tone and drive,
	// relative to their defaults. Square-rooted: the knobs span 15x and 4x, and a tone pot and an
	// amp's gain move a real bass a good deal less than that.
	const float ToneKnobRef = 380f, DriveKnobRef = 1.5f;

	// ── Bass ──
	void RenderBassBar( int barTick, int barTicks, int chord, int nextChord, Rng rng, Rng bassOrn,
		Rng exprRng )
	{
		int to = barTick + barTicks;

		// Metal's bass is either a low pedal point or a double of the riff, and punk takes the
		// same unison when it draws it. Both are RELATIONAL — no table can express "whatever the
		// guitar just played" — so this reads the riff's onsets instead of a pattern.
		if ( _riffBass && _riffOnsets.Count > 0 )
		{
			RenderBassFromRiff( chord, exprRng );
			return;
		}

		int root = ChordRoot( chord );
		var ex = Expr( "BASS" );
		int prevMidi = NoPrev;
		// Bass has its own ornament knob (BASS TRIPLETS), nudged up a touch by overall
		// kit busyness so a busy vibe gets a busier bass.
		float ornChance = _c.BassTriplets * 0.5f + _c.DrumBusy * 0.05f;

		var line = _bassPat.Slice( barTick, to, _sectionTick, _feel );
		Trace?.Add( TraceVoice.Bass, line );
		foreach ( var h in line )
		{
			int midi;
			if ( h.Value == Harmony.Approach )
			{
				// Walk only where the harmony actually moves. The approach cell fires at the end
				// of the pattern, but with 2 bars to a chord half of those ends land on the same
				// chord they began on — leading into a chord that isn't arriving just reads as a
				// wrong note, so the bar sits on its root instead. The draw is consumed either
				// way so the ornament stream downstream stays aligned.
				bool chordMoves = nextChord != chord;
				int target = ChordRoot( nextChord );
				int lead = target - (rng.Chance( 0.5f ) ? 1 : 2); // chromatic/step lead-in
				midi = chordMoves ? lead : root;
			}
			else
			{
				midi = root + h.Value;
				if ( h.Value == 0 && h.Tick > barTick && rng.Chance( _c.OctavePopChance ) ) midi += 12;
			}

			var vc = Roll( ex, midi, prevMidi, exprRng );
			prevMidi = midi;

			// Chop a standalone note into a 16th pair or triplet so the line reads "long long
			// short short" instead of even eighths. Its own stream, so the composition order is
			// untouched.
			if ( h.Value != Harmony.Approach && h.SpanTicks <= Timing.TicksPerEighth
				&& bassOrn.Chance( ornChance ) )
			{
				int n = bassOrn.Chance( 0.65f ) ? 2 : 3;        // 16th pair / 16th triplet
				int[] moves = { 0, 7, 12 };                     // root / fifth / octave
				for ( int k = 0; k < n; k++ )
				{
					int bm = midi + (k == 0 ? 0 : moves[bassOrn.Int( moves.Length )]);
					EmitBass( _time.EvenSpan( h.Tick, h.SpanTicks, k / (double)n ),
						_time.SpanSamples( h.Tick, h.SpanTicks / (double)n * 0.9 ), bm,
						_time.SpanSeconds( h.Tick, h.SpanTicks ) / n * 0.8,
						NoteGain( h.Vel ), vc );
				}
				continue;
			}

			EmitBass( _time.TickToSample( h.Tick ), _time.SpanSamples( h.Tick, h.SpanTicks * 0.95 ),
				midi, _time.SpanSeconds( h.Tick, h.SpanTicks ) * 0.8, NoteGain( h.Vel ), vc );
		}
	}

	// The riff-following mode. Wikipedia's Heavy metal bass puts it plainly: the bass is either
	// "a low pedal point as a foundation" or "doubling complex riffs and licks along with the
	// lead guitar". This is the second of those, and the pedal is what the fallback tables do.
	//
	// The bass plays the riff's onsets on the chord root — an octave below the guitar, ignoring
	// the guitar's chord tones, which is what makes it read as a doubling rather than a second
	// guitar. Muted chug cells are kept: they ARE the riff's rhythm.
	//
	// A doubling stops at the SIXTEENTH, whatever the guitar is doing. Where the riff runs at the
	// thirty-second the bass plays its accents — the chord statements — and leaves the tremolo to
	// the guitar, which is what a player does under one: four low notes a beat is mud, not a part.
	// The cut is metrical rather than physical, so it is a tick length: a sixteenth gallop's cells
	// already span a sixteenth and are untouched.
	void RenderBassFromRiff( int chord, Rng exprRng )
	{
		int root = ChordRoot( chord );
		var ex = Expr( "BASS" );
		int prev = NoPrev;
		foreach ( var h in _riffOnsets )
		{
			if ( h.SpanTicks < Timing.TicksPerEighth / 2 && h.Value != CompFigure.Ring ) continue;
			Trace?.Add( TraceVoice.Bass, h.Tick );
			var vc = Roll( ex, root, prev, exprRng );
			prev = root;
			EmitBass( _time.TickToSample( h.Tick ), _time.SpanSamples( h.Tick, h.SpanTicks * 0.95 ),
				root, _time.SpanSeconds( h.Tick, h.SpanTicks ) * 0.8,
				NoteGain( h.Vel ) * (h.Value == CompFigure.Mute ? 0.85f : 1f), vc, h.Value == CompFigure.Mute );
		}
	}

	// decaySec shapes only the synth: a string rings as long as its own loss lets it. `muted` is
	// a palm resting on the strings at the bridge.
	void EmitBass( int at, int dur, int midi, double decaySec, float gain, in Voicing vc, bool muted = false )
	{
		float amp = _c.BassVol * _c.BassBalance * BassLevel() * MixTrim( _prof.Mix.Low ) * gain;
		var inst = BassInstrument();
		if ( inst is BassString str )
		{
			if ( amp <= 0f || at < 0 || dur <= 0 ) return;
			// The string is not a patch, so it is deferred to the render windows (Defer) rather than
			// queued. The queue carries a one-sample marker that sums to silence, so the score and
			// the grid still see the note.
			RenderPatch( at, 1, Midi( midi ), new Patch { Osc = 0, Voices = 1, Amp = amp, Attack = 0.004f }, mono: true );
			var tuned = str.Tuned( MathF.Sqrt( Math.Max( 0.05f, _c.BassCutoff ) / ToneKnobRef ),
				MathF.Sqrt( Math.Max( 0f, _c.BassDrive ) / DriveKnobRef ) );
			StereoGains( 0f, out float gL, out float gR );
			var bl = _bufL; var br = _bufR; int sr = _sr; float f = Midi( midi );
			float bend = vc.BendSemis, bendTime = vc.BendTime, scoop = vc.ScoopSemis;
			Defer( at, at + dur + BassString.Tail( sr ), ( from, to ) => tuned.Render( bl, br, gL, gR, at, dur, f,
				amp, gain, muted, bend, bendTime, scoop, sr, from, to ) );
			return;
		}

		// The synth bass (Synth/PopSynth.cs). A note that starts where the last one ended glides
		// into it when the patch glides; otherwise the expression's own bend-in is the glide.
		if ( amp <= 0f || at < 0 || dur <= 0 ) return;
		RenderPatch( at, 1, Midi( midi ), new Patch { Osc = 0, Voices = 1, Amp = amp, Attack = 0.004f }, mono: true );
		var pt = PopTones.Bass[_popBass];
		float from = 0f;
		bool legato = _popBassPrev != NoPrev && at - _popBassEnd < (int)(0.02f * _sr) && at >= _popBassEnd - dur;
		if ( pt.Glide > 0f && legato && _popBassPrev != midi ) from = Midi( _popBassPrev );
		else if ( vc.BendSemis != 0f ) { from = Midi( midi ) * MathF.Pow( 2f, vc.BendSemis / 12f ); pt.Glide = vc.BendTime / 3f; }
		pt.Drive = 1f + (pt.Drive - 1f) * MathF.Sqrt( Math.Max( 0f, _c.BassDrive ) / DriveKnobRef );
		{
			int sr = _sr; float f = Midi( midi ), vel = Math.Clamp( gain, 0f, 1f );
			float tone = MathF.Sqrt( Math.Max( 0.05f, _c.BassCutoff ) / ToneKnobRef );
			uint seed = Seed( at, midi, 1 );
			var patch = pt;
			Defer( at, at + PopSynth.Length( dur, patch, sr ), ( a, b ) => PopSynth.Render( Out( 0f, a, b ), sr, at, dur, f,
				amp, vel, tone, 0f, from, patch, seed ) );
		}
		_popBassPrev = midi; _popBassEnd = at + dur;
	}
}
