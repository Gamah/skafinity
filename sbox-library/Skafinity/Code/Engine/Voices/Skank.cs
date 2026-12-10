using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// Ska's comp: the skank guitar (the signature offbeat chop) or the reggae organ bubble.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	// Both instruments are physical models (Synth/SkankGuitar.cs, Synth/SkankOrgan.cs) rather than
	// Patches, and RenderEvent only knows Patches, so they are synthesised here, during the plan,
	// straight into the buffer as the kit is. Each note is still queued through RenderPatch, silent
	// (zero cutoff, so the filter passes nothing), because the queue is the song's record of what
	// played: --score, --grid and Onsets() read it, and RenderPatch is what splits a note into its
	// double-tracked takes. The model then plays each queued take.

	/// <summary>Output level of the guitar rig and the organ cabinet, set so each voice measures
	/// where the subtractive voices it replaced did under <c>--levels</c>.</summary>
	const float SkankLevel = 0.212f, OrganLevel = 0.382f;
	/// <summary>The organ's valve preamp: barely past linear.</summary>
	const float OrganDrive = 1.1f;

	// Ska's comp is ONE instrument per song, the skank guitar or the organ, playing where the figure
	// says (CompFigure.SkaPunk): normally every offbeat, sometimes a two-bar figure that pushes into
	// the next bar. The rocksteady 7th/9th voicings the song drew are what make the chop read as ska
	// rather than as a bright rock stab.

	/// <summary>What the comp plays around each hit of the song's own figure, drawn per song
	/// (<c>_compShape</c>) whichever instrument has it: (offset and length in sixteenths, velocity),
	/// a length of 0 being the CHOP knob's. Every shape plays the offbeat, and anything it adds comes
	/// after it, on the way back up: a chord a sixteenth before the chop is a flam, and chords on
	/// the sixteenths either side of it fill the beat rather than leaving the offbeat to stand out.
	/// Loud, hemiola and ornament bars play their hits as plain chops.</summary>
	static readonly (int At, float Len, float Vel)[][] CompShapes =
	{
		new[] { (0, 0f, 1f) },                                        // the chop
		new[] { (0, 0.8f, 1f), (1, 0.8f, 0.7f) },                     // the chop and its echo, "chk-a"
	};

	void RenderSkankBar( List<Hit> hits, int chord, Rng exprRng, bool plain )
	{
		// The guitar sits an octave above the bass register; the organ an octave over the guitar,
		// where its 16' and close-voiced tones stay clear of the bass's.
		var tones = ChordMidis( Register( 2 ), chord, _barTick );
		var organVc = Roll( Expr( "ORGAN" ), 0, NoPrev, exprRng );
		var shape = plain ? CompShapes[_compShape] : CompShapes[0];
		// The onsets a shape adds sum incoherently, so it is levelled by their RMS against the chop.
		float energy = 0f;
		foreach ( var (_, _, v) in shape ) energy += v * v;
		float trim = _compTrim / MathF.Sqrt( energy );
		const int Six = Timing.TicksPerBeat / 4;
		foreach ( var h in hits )
			foreach ( var (at, len, v) in shape )
			{
				// Adjacent hits' shapes meet on the sixteenth between them: it is played once.
				int tick = h.Tick + at * Six;
				if ( tick < 0 || tick <= _compLastTick ) continue;
				_compLastTick = tick;
				int span = len > 0f ? (int)(len * Six)
					: (int)(Timing.TicksPerEighth * Math.Clamp( _c.SkankChop, 0.15f, 1f ));
				float vel = h.Vel * v;
				if ( _compOrgan ) Bubble( tick, span, vel, tones, trim, organVc );
				else Chop( tick, span, vel, tones, trim );
			}
	}

	void Chop( int tick, int spanTicks, float vel, int[] tones, float trim )
	{
		int at = _time.TickToSample( tick ), chop = _time.SpanSamples( tick, spanTicks );
		float vol = _c.SkankVol * _c.SkankBalance * _midMul * trim;
		int first = _events.Count;
		foreach ( var m in tones )
			RenderPatch( at, chop, Midi( m ), Silent( vol / tones.Length * NoteGain( vel ) ) );
		if ( vol > 0f ) PlayChop( first, tones.Length, vel, vol );
	}

	void Bubble( int tick, int lenTicks, float vel, int[] tones, float trim, in Voicing organVc )
	{
		float ovol = _c.OrganVol * _c.OrganBalance * _midMul * trim;
		if ( ovol <= 0f ) return;
		int at = _time.TickToSample( tick ), dur = _time.SpanSamples( tick, Math.Max( 1, lenTicks ) );
		int first = _events.Count;
		foreach ( var m in tones )
		{
			var organ = Silent( ovol / tones.Length * NoteGain( vel ) );
			organ.Vibrato = _c.OrganVibrato;
			ApplyVoicing( ref organ, organVc );
			RenderPatch( at, dur, Midi( m + 12 ), organ );
		}
		PlayBubble( first, tones.Length, ovol );
	}
	/// <summary>A queued note that renders nothing: zero cutoff closes the low-pass completely and
	/// a near-zero decay ends it within a few samples.</summary>
	static Patch Silent( float amp ) => new Patch
	{
		Osc = 0, Voices = 1, Amp = amp, Attack = 0f, Decay = 1e-4, Sustained = false,
		Cutoff = 0f, CutEnv = 0f, Drive = 0f,
	};

	/// <summary>The takes RenderPatch queued from <paramref name="first"/>, as [tone][take]:
	/// it appends every take of one tone before the next tone.</summary>
	int TakesQueued( int first, int tones ) => tones > 0 ? (_events.Count - first) / tones : 0;

	// One chop per take: every tone of the take through one rig, the way one guitarist plays it.
	// Each take is deferred to the render windows (Defer) with its notes copied out of the queue.
	void PlayChop( int first, int tones, float vel, float vol )
	{
		int takes = TakesQueued( first, tones );
		int sr = _sr;
		float cutoff = _c.SkankCutoff, drive = _c.SkankDrive, highpass = _c.SkankHighpass;
		float gain = vol * SkankLevel, send = SkankSend;
		for ( int t = 0; t < takes; t++ )
		{
			int s0 = int.MaxValue;
			for ( int k = 0; k < tones; k++ ) s0 = Math.Min( s0, _events[first + k * takes + t].Start );
			if ( s0 >= _bufL.Length ) continue;
			var offs = new int[tones];
			var freqs = new float[tones];
			var holds = new int[tones];
			var amps = new float[tones];
			for ( int k = 0; k < tones; k++ )
			{
				var ev = _events[first + k * takes + t];
				offs[k] = ev.Start - s0;
				freqs[k] = ev.Freq;
				holds[k] = ev.Dur;
				amps[k] = ev.P.Amp * tones / vol;
			}
			uint seed = Seed( s0, tones, t );
			float pan = _events[first + t].P.Pan;
			Defer( s0, s0 + SkankGuitar.Length( offs, holds, sr ), ( a, b ) =>
			{
				var (buf, used) = SkankGuitar.Chop( offs, freqs, holds, amps, vel, sr, seed );
				SkankGuitar.Rig( buf, used, sr, cutoff, drive, highpass );
				Stamp( buf, used, s0, pan, gain, send, a, b );
			} );
		}
	}

	// One bubble per take: every key of the take through one rotary cabinet.
	void PlayBubble( int first, int tones, float vol )
	{
		int takes = TakesQueued( first, tones );
		if ( takes == 0 ) return;
		int rel = (int)(0.01f * _sr) + 1;
		int sr = _sr;
		float cutoff = _c.OrganCutoff, drive = OrganDrive, gain = vol * OrganLevel, send = OrganSend;
		for ( int t = 0; t < takes; t++ )
		{
			int s0 = int.MaxValue, end = 0;
			for ( int k = 0; k < tones; k++ )
			{
				var ev = _events[first + k * takes + t];
				s0 = Math.Min( s0, ev.Start );
				end = Math.Max( end, ev.Start + ev.Dur );
			}
			if ( s0 >= _bufL.Length ) continue;
			var keys = new NoteEvent[tones];
			for ( int k = 0; k < tones; k++ ) keys[k] = _events[first + k * takes + t];
			int len = end - s0 + rel, take = t;
			float pan = _events[first + t].P.Pan;
			Defer( s0, s0 + len, ( a, b ) =>
			{
				var buf = new float[len];
				for ( int k = 0; k < keys.Length; k++ )
				{
					var ev = keys[k];
					// Two takes are two microphones on one rotary speaker, a quarter turn apart.
					SkankOrgan.Key( buf, ev.Start - s0, ev.Start, ev.Dur, sr, ev.Freq, ev.P.Amp * tones / vol,
						ev.P.Vibrato, ev.P.VibDepth, take * 0.25f, Seed( ev.Start, k, take ) );
				}
				SkankOrgan.Cabinet( buf, buf.Length, sr, cutoff, drive );
				Stamp( buf, buf.Length, s0, pan, gain, send, a, b );
			} );
		}
	}

	void Stamp( float[] buf, int n, int at, float pan, float gain, float send, int from, int to )
	{
		StereoGains( pan, out float gL, out float gR );
		var o = Out( send, from, to );
		int end = Math.Min( to, at + n );
		for ( int i = Math.Max( from, at ); i < end; i++ )
		{
			float v = buf[i - at] * gain;
			o.Add( i, v * gL, v * gR );
		}
	}

	static uint Seed( int start, int k, int take ) =>
		unchecked( (uint)start * 2654435761u ^ (uint)(k * 40503 + take * 977 + 1) * 2246822519u );
}
