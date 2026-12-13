using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// The guitar comps: the rock riff, the country strum, the punk downstroke and the metal gallop.
// Each plays its genre's own figure (see CompFigure) — what they share is the voice, not the
// rhythm.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	// The rhythm guitar's timbre, per genre. This is the part that belongs NEXT TO THE VOICE
	// rather than in GenreProfile: it is the sound of one instrument, not the identity of the
	// genre. Country is a clean bright strum, rock an overdriven chunk, punk brighter and
	// snottier, metal heavy and tight.
	// Level, like the bass's, is measured rather than guessed (`--levels`): punk's constant
	// downstrokes put 5 dB more energy into the mix than rock's placed riff at the same balance,
	// which is exactly the "the backing is too loud" the comp rewrite exposed. The comp is meant
	// to sit UNDER the kit — it is the bed, not the song.
	// The notes EmitGuitar plays take Drive and Level from here and their sound from
	// RhythmGtrRig; CutEnv and Reso reach only the ending's chord, which Compose.cs builds as a
	// synth patch.
	(float Drive, float CutEnv, float Reso, float Level) RhythmGtrTone() => _genre switch
	{
		// Ska-punk plays this voice only in its LOUD sections (the verses are the skank), so this is the
		// third-wave chorus tone specifically: brighter than punk's and driven past DirtyChord, so
		// the chorus lands as power chords while the clean skank keeps the song's 7ths and 9ths.
		// Level sits above punk's because the loud figures are placed hits rather than a wall of
		// downstrokes — fewer onsets carrying the same section.
		0 => (2.2f + MathF.Max( 1f, _c.RhythmGtrDrive ), 2400f, 0.75f, 0.45f),       // ska-punk chorus
		2 => (0.8f + 0.3f * MathF.Max( 1f, _c.RhythmGtrDrive ), 2600f, 0.8f, 0.55f), // country strum
		3 => (4f + MathF.Max( 1f, _c.RhythmGtrDrive ), 1100f, 0.7f, 0.80f),          // metal riff
		4 => (2.2f + MathF.Max( 1f, _c.RhythmGtrDrive ), 2000f, 0.75f, 0.35f),       // punk downstrokes
		_ => (1.5f + MathF.Max( 1f, _c.RhythmGtrDrive ), 1400f, 0.8f, 0.50f),        // rock riff
	};

	/// <summary>Effective drive at which the rhythm guitar stops playing thirds. Rock reaches this
	/// a notch above its DISTORTION minimum, punk and metal are always past it, and country's clean
	/// strum never is — which is the line a real player draws too.</summary>
	const float DirtyChord = 3f;

	/// <summary>The chord the RHYTHM GUITAR plays: the song's voicing, minus the third once the amp
	/// is driven.
	///
	/// A THIRD THROUGH HEAVY GAIN IS NOT A CHORD, IT IS A BEAT NOTE. Distortion is a non-linearity,
	/// so it generates sum and difference tones between everything fed into it; a root and a fifth
	/// are a simple enough ratio to survive that, and a third is not. This is the whole reason
	/// electric guitarists play power chords through a driven amp and full triads through a clean
	/// one, and playing a rock triad at DISTORTION 4 read exactly the way it reads on a real amp —
	/// "something is out of tune".
	///
	/// The SONG's voicing is untouched (every chordal voice still agrees what the chord IS — see
	/// ComposePlan): this drops a note on the way out of one voice. A sus4 or a power chord has no
	/// third and passes through whole, which is why those voicings work driven in the first place.
	/// The keys keep the third, so the band still states the quality — guitar on the fifths,
	/// keyboard on the colour, which is how the parts are actually divided.</summary>
	int[] GuitarMidis( int baseMidi, int chord, int tick )
		=> DrivenVoicing( ChordMidis( baseMidi, chord, tick ), ChordOffsets( chord, tick ) );

	/// <summary>As <see cref="GuitarMidis"/>, for pitches the caller already has (the ending
	/// builds its chord from a root degree rather than a progression slot). The spelling those
	/// pitches were built from comes in with them, because a sus4 arrives as a sus4 and leaves as
	/// a power chord once its third lands (see MusicGen.VoicingAt) — the guitar plays the
	/// suspension whole and drops the note it resolves to.</summary>
	/// <param name="offsets">What each pitch IS, aligned one-for-one with
	/// <paramref name="tones"/>. It is NOT interchangeable with the song's <c>_voicing</c>: the
	/// chord plan rotates, so which offset the ith pitch carries changes chord to chord
	/// (<see cref="MusicGen.ChordOffsets"/>). Handed <c>_voicing</c> instead, this would drop
	/// whatever note happened to land in the third's array position.</param>
	int[] DrivenVoicing( int[] tones, int[] offsets )
	{
		if ( RhythmGtrTone().Drive < DirtyChord ) return tones;
		var keep = new List<int>( tones.Length );
		for ( int i = 0; i < tones.Length && i < offsets.Length; i++ )
			if ( offsets[i] != Harmony.Third ) keep.Add( tones[i] );
		return keep.Count > 0 ? keep.ToArray() : tones;
	}

	/// <summary>One guitar note. Everything above funnels through here so the accent/energy
	/// scaling (and the genre's mix trim) is applied in exactly one place.</summary>
	/// <param name="nudgeMs">A sub-musical offset in MILLISECONDS, for the strum spread. It is not
	/// a tick offset: a tick is a musical unit and scales with tempo, so a "couple of ticks per
	/// string" is 5 ms at metal tempo and 25 ms at country's — which is a guitar audibly out of
	/// time, not a strum. Anything that is a physical gesture rather than a musical position
	/// belongs in real time (the kit's push/lay-back is in samples for the same reason).</param>
	void EmitGuitar( int tick, int durTicks, int midi, float vel, bool ring, int voices,
		float nudgeMs = 0f )
		=> EmitGuitarAt( _time.TickToSample( tick ) + (int)(nudgeMs * 0.001f * _sr),
			_time.SpanSamples( tick, durTicks ), midi, vel, ring, voices );

	/// <summary>As <see cref="EmitGuitar"/>, placed in samples: the ending rings past the last tick.</summary>
	void EmitGuitarAt( int at, int dur, int midi, float vel, bool ring, int voices )
	{
		var (drive, _, _, level) = RhythmGtrTone();
		int first = _events.Count;
		// Read as a guitar by GuitarSynth.Render, not as a synth patch: see there.
		RenderPatch( at, dur, Midi( midi ), new Patch
		{
			Osc = GuitarModel, Voices = 1,
			Amp = _c.RhythmGtrVol * _c.RhythmGtrBalance * level * _midMul / Math.Max( 1, voices )
				* NoteGain( vel ) * _compTrim,
			Sustained = ring, Breath = Math.Clamp( vel, 0f, 1f ),
			Cutoff = _c.RhythmGtrCutoff, Drive = drive, Pan = 0f,
		} );
		// The pitched render (Synth/Render.cs) does not dispatch on GuitarModel, so each take is
		// deferred to the render windows (Defer), and its queued event stays behind as the score's
		// record of the note at an amplitude nothing can hear.
		var rig = RhythmGtrRig( _genre );
		float send = RhythmGtrSend; int sr = _sr;
		for ( int k = first; k < _events.Count; k++ )
		{
			var ev = _events[k];
			var note = ev;
			Defer( note.Start, note.Start + note.Dur, ( a, b ) => GuitarSynth.Render( Out( send, a, b ), note, rig, sr, a, b ) );
			if ( ev.P.Amp > 0f ) ev.P = new Patch { Voices = 1, Amp = 1e-30f, Cutoff = 100f };
			_events[k] = ev;
		}
	}

	/// <summary>The Patch.Osc that marks a note event as a rhythm-guitar note.</summary>
	internal const int GuitarModel = 4;

	/// <summary>
	/// The rhythm guitar's rig, per genre: string, pickup, amp and cab (see GuitarRig). The
	/// DISTORTION knob reaches the amp through <see cref="RhythmGtrTone"/>'s drive, which is
	/// squared into the preamp's gain, and TONE is the treble shelf.
	///
	/// A pickup near the bridge barely hears a low string's fundamental, so only metal's sits
	/// there; the others sit far enough up the string to keep the chord's body. Country is a single
	/// coil through a clean open-back combo: bright, twangy, a pickup resonance high enough to keep
	/// the pick's edge. The driven genres are humbuckers into a closed 4x12: the box thump, a
	/// break-up dip under a presence peak, nothing above ~6 kHz. Rock is a crunch, not high gain.
	/// Metal cuts its lows before the clipper so the palm-muted chug stays tight rather than
	/// farting out, scoops the mids after it, and keeps its weight in the box thump and a dark top.
	/// Punk plays an octave up with less gain and no scoop: body and midrange, not fizz.
	/// </summary>
	internal static GuitarRig RhythmGtrRig( int genre ) => genre switch
	{
		2 => new GuitarRig   // country: Telecaster-style single coil, clean combo
		{
			PickPos = 0.16f, PickHz = 2000f, RingT60 = 9f, RingDampHz = 20000f,
			MuteT60 = 4f, MuteDampHz = 1500f, MutePickHz = 500f,
			PickupPos = 0.16f, PickupHz = 3800f, PickupQ = 1.2f,
			Gain = 0.25f, TightHz = 150f, TightDb = 0f, Bias = 0.1f, MidHz = 800f, MidDb = -1f,
			CabLowHz = 70f, ThumpDb = 3f, DipHz = 1500f, DipDb = 0f,
			PresenceHz = 3000f, PresenceDb = 3f, CabHighHz = 6500f, Level = 2.37f,
		},
		3 => new GuitarRig   // metal: high-gain humbucker, tight and scooped
		{
			PickPos = 0.12f, PickHz = 1500f, RingT60 = 6f, RingDampHz = 14000f,
			MuteT60 = 4f, MuteDampHz = 1500f, MutePickHz = 500f,
			PickupPos = 0.12f, PickupHz = 2400f, PickupQ = 1.2f,
			Gain = 1f, TightHz = 400f, TightDb = -2f, Bias = 0.2f, MidHz = 900f, MidDb = -4f,
			CabLowHz = 70f, ThumpDb = 7f, DipHz = 1300f, DipDb = -4f,
			PresenceHz = 3000f, PresenceDb = -1f, CabHighHz = 3800f, Level = 1.27f,
		},
		4 => new GuitarRig   // punk: an open crunch, less gain than rock, with the body left in
		{
			PickPos = 0.14f, PickHz = 1500f, RingT60 = 6f, RingDampHz = 14000f,
			MuteT60 = 4f, MuteDampHz = 1500f, MutePickHz = 500f,
			PickupPos = 0.2f, PickupHz = 2400f, PickupQ = 1.1f,
			Gain = 0.3f, TightHz = 150f, TightDb = 0f, Bias = 0.25f, MidHz = 1000f, MidDb = 0f,
			CabLowHz = 70f, ThumpDb = 8f, DipHz = 1300f, DipDb = -1f,
			PresenceHz = 2800f, PresenceDb = 0f, CabHighHz = 4200f, Level = 1.37f,
		},
		_ => new GuitarRig   // rock and ska-punk's chorus: humbucker crunch into a 4x12
		{
			PickPos = 0.14f, PickHz = 1500f, RingT60 = 6f, RingDampHz = 14000f,
			MuteT60 = 4f, MuteDampHz = 1500f, MutePickHz = 500f,
			PickupPos = 0.22f, PickupHz = 2400f, PickupQ = 1.1f,
			Gain = 0.2f, TightHz = 150f, TightDb = -1f, Bias = 0.2f, MidHz = 700f, MidDb = 0f,
			CabLowHz = 80f, ThumpDb = 6f, DipHz = 1300f, DipDb = -2f,
			PresenceHz = 2800f, PresenceDb = 1f, CabHighHz = 4800f, Level = 1.46f,
		},
	};

	// ── Rock: a two-bar riff motif ──
	// Placed hits that ring, not an every-eighth chug. RhythmGtrChug shortens the ringing hits
	// toward a palm mute; the figure decides WHERE they are.
	void RenderRiffBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		float chug = Math.Clamp( _c.RhythmGtrChug, 0f, 1f );
		int root = ChordRoot( chord ) + 12;               // chunky register, an octave up
		int triBase = Register( 1 );
		foreach ( var h in hits )
		{
			bool ring = h.Value != CompFigure.Mute;
			if ( h.Value == CompFigure.Mute )
			{
				EmitGuitar( h.Tick, Math.Max( 1, (int)(h.SpanTicks * (0.5f - 0.25f * chug)) ),
					root, h.Vel * 0.65f, false, 1 );
				continue;
			}
			int len = (int)(CompLen( h.SpanTicks, h.Value == CompFigure.Ring )
				* (h.Value == CompFigure.Ring ? 1f - 0.4f * chug : 0.9f));
			foreach ( var (t, d) in ChordSegments( h.Tick, Math.Max( 1, len ) ) )
			{
				var tones = GuitarMidis( triBase, chord, t );
				foreach ( var m in tones )
					EmitGuitar( t, d, m, h.Vel, ring, tones.Length );
			}
		}
	}

	// ── Country: the "chick" ──
	// A clean strum of the full voicing on the offbeats, over the bass's "boom". Bright, short
	// and never distorted — the genre's bite comes from the twang, not from gain.
	void RenderStrumBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		float chug = Math.Clamp( _c.RhythmGtrChug, 0f, 1f );
		int triBase = Register( 1 );
		foreach ( var h in hits )
		{
			int len = Math.Max( 1, (int)(CompLen( h.SpanTicks, true ) * (0.7f - 0.4f * chug)) );
			// A strum is not a block chord: the strings sound in sequence. ~4 ms per string is a
			// pick crossing them — enough for the ear to hear the gesture, short enough that the
			// chord still lands on the beat.
			//
			// THE ORDER IS BY PITCH, not by array position. A pick crosses the strings low to high,
			// and the array is in voice order — which the chord plan rotates and octave-shifts, so
			// its ith entry is not its ith lowest note. Nudging by index would spread the strum in
			// whatever order the inversion happened to come out in, which is a hand that reorders
			// the strings between chords.
			foreach ( var (t, d) in ChordSegments( h.Tick, len ) )
			{
				var tones = GuitarMidis( triBase, chord, t );
				var order = new int[tones.Length];
				for ( int i = 0; i < order.Length; i++ ) order[i] = i;
				Array.Sort( order, ( a, b ) => tones[a].CompareTo( tones[b] ) );
				for ( int i = 0; i < order.Length; i++ )
					EmitGuitar( t, d, tones[order[i]], h.Vel, true, tones.Length, nudgeMs: i * 4f );
			}
		}
	}

	// ── Punk: downstrokes ──
	// Every hit is the same hit, hard and short, one chord per bar. The genre's whole rhythmic
	// idea is that nothing varies, so the only shaping is the accent pattern underneath.
	void RenderDownstrokeBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		float chug = Math.Clamp( _c.RhythmGtrChug, 0f, 1f );
		int root = ChordRoot( chord ) + 12;
		int triBase = Register( 1 );
		foreach ( var h in hits )
		{
			int len = Math.Max( 1, (int)(CompLen( h.SpanTicks, true ) * (0.85f - 0.35f * chug)) );
			foreach ( var (t, d) in ChordSegments( h.Tick, len ) )
			{
				var tones = GuitarMidis( triBase, chord, t );
				foreach ( var m in tones )
					EmitGuitar( t, d, m, h.Vel, true, tones.Length );
			}
		}
	}

	// ── Metal: the palm-muted gallop ──
	// The figure is authored at the sixteenth. Muted cells are the low root with no chord at all;
	// ring cells open into the power chord. That contrast IS the riff.
	void RenderGallopBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		float chug = Math.Clamp( _c.RhythmGtrChug, 0f, 1f );
		int root = ChordRoot( chord );                    // low, chunky — no octave bump
		int triBase = Register( 0 );
		foreach ( var h in hits )
		{
			if ( h.Value == CompFigure.Mute )
			{
				EmitGuitar( h.Tick, Math.Max( 1, (int)(h.SpanTicks * Math.Max( 0.25f, 0.55f - 0.3f * chug )) ),
					root, h.Vel * 0.6f, false, 1 );
				continue;
			}
			int len = Math.Max( 1, (int)(CompLen( h.SpanTicks, true ) * 0.9f) );
			foreach ( var (t, d) in ChordSegments( h.Tick, len ) )
			{
				var tones = GuitarMidis( triBase, chord, t );
				foreach ( var m in tones )
					EmitGuitar( t, d, m, h.Vel, true, tones.Length );
			}
		}
	}
}
