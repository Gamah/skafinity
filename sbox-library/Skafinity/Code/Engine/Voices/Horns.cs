using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// The backing horn section, panned across the stereo field.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	// ── Backing horns (panned spread) ──
	// The figure is a TWO-BAR call and response (see MusicGen.HornFigure): the section states a
	// line and then answers it, which is what a horn section does and what a single reused
	// eight-slot mask could never express. On top of that a dedicated stream breaks the stabs up
	// with rolling arpeggios, 16th pairs and grace pickups so even a repeated call is played
	// slightly differently.
	void RenderHornStabs( int barTick, int barTicks, int chord, Rng orn, Rng exprRng )
	{
		int spe = _time.Spe;
		int baseMidi = Register( 2 );
		var tones = ChordMidis( baseMidi, chord, barTick );
		float spread = _c.PanAmount * 0.7f;
		float sectionGain = TuneFor( _sectionType ) != null ? 0.7f : 1f;
		int six = spe / 2;
		float ornChance = 0.18f + _c.TripletChance; // ~0.24 default; rides the same knob

		// Section expression — vibrato + a chance of a scoop/fall, rolled once per onset and
		// applied to every tone of that stab so the whole section bends together.
		var ex = Expr( "HORNS" );
		Voicing hornVc = default;
		float gainNow = 1f;
		int tickNow = barTick;

		// one chord-tone voice
		void Note( int at, int dur, int k, double dec, float gain )
		{
			var horn = new Patch
			{
				Osc = 1, Voices = 3, Detune = _c.Detune,
				Amp = _c.HornVol * _c.HornBalance * _midMul / tones.Length * gain * sectionGain
					* NoteGain( gainNow ),
				Attack = 0.008f, Decay = dec,
				Sustain = 0.2f, Sustained = false,
				Cutoff = _c.HornCutoff, CutEnv = 1200f, Reso = 1.0f,
				Drive = _c.HornDrive,
				Pan = spread * (k / (float)Math.Max( 1, tones.Length - 1 ) * 2f - 1f),
				Vibrato = _c.MelodyVibrato,
			};
			ApplyVoicing( ref horn, hornVc );
			float blow = Math.Clamp( gain * NoteGain( gainNow ), 0f, 1f );
			EmitHorn( at, dur, Midi( tones[k] ), horn, SectionChair( k, tones.Length ),
				HornDynFloor + (1f - HornDynFloor) * blow );
		}

		// full block chord stab
		void Stab( int at, int dur, double dec, float gain )
		{
			for ( int k = 0; k < tones.Length; k++ ) Note( at, dur, k, dec, gain );
		}

		// When the section is singing a tune, the horns ANSWER it — they do not double it. The
		// lead and the section are the same instrument in nearly the same register, so a full
		// two-bar stab figure under a horn melody reads as two lead lines fighting. The call bar
		// belongs to the melody; the horns take the answer bar, quieter.
		bool answerOnly = TuneFor( _sectionType ) != null;

		foreach ( var h in _hornFig.Slice( barTick, barTick + barTicks, _sectionTick, _feel ) )
		{
			if ( answerOnly && ((h.Tick - _sectionTick) / barTicks) % 2 == 0 ) continue;
			int at = _time.TickToSample( h.Tick );
			double secPerEighth = _time.SpanSeconds( h.Tick, Timing.TicksPerEighth );
			tickNow = h.Tick; gainNow = h.Vel;
			hornVc = Roll( ex, baseMidi, NoPrev, exprRng );

			if ( six > 0 && orn.Chance( ornChance ) )
			{
				float r = orn.Next();
				if ( r < 0.4f )
				{
					// rolling arpeggio: chord tones climb across a 16th-triplet
					int step = spe / 3;
					for ( int k = 0; k < tones.Length; k++ )
						Note( _time.EvenSpan( h.Tick, Timing.TicksPerEighth, k / 3.0 ),
							(int)(step * 0.9f), k, secPerEighth / 3 * 0.8, 1f );
					continue;
				}
				if ( r < 0.75f )
				{
					// 16th pair: stab on the beat, softer echo on the "e"
					Stab( at, (int)(six * 0.85f), secPerEighth * 0.5 * 0.8, 1f );
					Stab( _time.TickToSample( h.Tick + Timing.TicksPerEighth / 2 ),
						(int)(six * 0.85f), secPerEighth * 0.5 * 0.7, 0.6f );
					continue;
				}
				// grace pickup: a soft single tone just before the block stab
				Note( _time.TickToSample( h.Tick - Timing.TicksPerEighth / 2 ), (int)(six * 0.8f), 0,
					secPerEighth * 0.5 * 0.6, 0.5f );
				Stab( at, (int)(spe * 0.6f), 0.22, 1f );
				continue;
			}

			// plain stab — length varies a touch so even straight bars aren't identical
			float lenMul = 0.45f + orn.Next() * 0.35f;
			Stab( at, (int)(spe * lenMul), 0.22, 1f );
		}
	}

	/// <summary>How soft the section's softest note is blown, as a share of full blowing.</summary>
	const float HornDynFloor = 0.35f;

	/// <summary>Who plays chord tone <paramref name="k"/> of <paramref name="n"/>, lowest first: the
	/// trombone takes the bottom, the trumpet the top, saxophones fill between.</summary>
	static HornKind SectionChair( int k, int n )
	{
		if ( n >= 3 && k == 0 ) return HornKind.Trombone;
		if ( k == n - 1 && n >= 2 ) return HornKind.Trumpet;
		return HornKind.Sax;
	}

	/// <summary>Brings the brass model to the level the section's Patch amplitudes were balanced
	/// at (equal RMS over a song).</summary>
	const float HornLevel = 0.639f;

	/// <summary>Scales the TONE knob onto the instruments' corner frequencies: its default is the
	/// instruments as fitted.</summary>
	const float HornToneRef = 3200f;

	/// <summary>Marks a horn's events in the pitched queue so the subtractive renderer adds nothing
	/// audible for them (see <see cref="EmitHorn"/>).</summary>
	const float HornMarker = 1e-30f;

	// The pitched queue renders every event through RenderEvent's subtractive path. A horn note
	// still goes through RenderPatch, which decides its takes, their timing, pan and variation and
	// is what the score and the onset diagnostics read; its Amp is scaled down by HornMarker and
	// its envelope cut to a few samples, so that render is inaudible, and the note itself is
	// synthesised here, into the buffer, from the takes RenderPatch queued.
	void EmitHorn( int at, int dur, float freq, Patch p, HornKind kind, float dyn )
	{
		int first = _events.Count;
		var q = p;
		q.Amp = p.Amp * HornMarker;
		q.Attack = 0f; q.Decay = 0.0; q.Sustained = false;
		RenderPatch( at, dur, freq, q );
		if ( p.Amp <= 0f ) return;
		float tone = _c.HornCutoff / HornToneRef;
		for ( int e = first; e < _events.Count; e++ )
		{
			var ev = _events[e];
			var n = new HornNote
			{
				Start = ev.Start, Dur = ev.Dur, Freq = ev.Freq,
				Amp = ev.P.Amp / HornMarker * HornLevel, Pan = ev.P.Pan, Kind = kind, Dyn = dyn,
				Bright = tone * ev.P.Cutoff / p.Cutoff,
				Decay = p.Decay, PhaseSeed = ev.P.PhaseSeed,
				Vibrato = p.Vibrato, VibDepth = p.VibDepth,
				BendSemis = p.BendSemis, BendTime = p.BendTime, ScoopSemis = p.ScoopSemis,
				BendUpSemis = p.BendUpSemis, BendUpStart = p.BendUpStart,
				BendUpTime = p.BendUpTime, BendUpHold = p.BendUpHold,
			};
			float send = HornSend; int sr = _sr;
			Defer( n.Start, n.Start + n.Dur, ( a, b ) => HornSynth.Render( n, Out( send, a, b ), a, b, sr ) );
		}
	}
}
