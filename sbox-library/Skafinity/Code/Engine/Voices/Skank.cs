using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// The ska skank guitar (the signature offbeat chop) and the reggae organ bubble.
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

	// The chop lands where the figure says (CompFigure.SkaPunk), which is normally every offbeat but
	// may be a two-bar figure that pushes into the next bar. The rocksteady 7th/9th voicings the
	// song drew are what make the chop read as ska rather than as a bright rock stab.
	void RenderSkankBar( List<Hit> hits, int chord, Rng rng, Rng exprRng )
	{
		// The skank and the organ sit an octave above the bass register. The organ shares the
		// guitar's octave because its figure keeps off the chop; an octave lower, its 16' and
		// close-voiced chord tones land among the bass's and beat against each other.
		int gBase = Register( 2 );
		var tones = ChordMidis( gBase, chord, _barTick );
		var organVc = Roll( Expr( "ORGAN" ), 0, NoPrev, exprRng );

		foreach ( var h in hits )
		{
			int at = _time.TickToSample( h.Tick );
			int chop = _time.SpanSamples( h.Tick,
				Timing.TicksPerEighth * Math.Clamp( _c.SkankChop, 0.15f, 1f ) );

			float vol = _c.SkankVol * _c.SkankBalance * _midMul * _compTrim;
			int first = _events.Count;
			foreach ( var m in tones )
				RenderPatch( at, chop, Midi( m ), Silent( vol / tones.Length * NoteGain( h.Vel ) ) );
			if ( vol > 0f ) PlayChop( first, tones.Length, h.Vel, vol );
		}
		if ( _organBubble ) RenderBubbleBar( hits, tones, organVc );
	}

	/// <summary>Where the organ plays against the chop, drawn per song (<c>_organFig</c>): each is an
	/// organ part that keeps out of the guitar's way rather than doubling it. Positions and lengths
	/// are in sixteenths from each chop, which sits on the offbeat.</summary>
	static readonly (int At, float Len)[][] BubbleFigures =
	{
		new[] { (-1, 0.8f), (1, 0.8f) },   // the bubble: the sixteenths either side of the chop
		new[] { (-2, 1.4f) },              // on the beat, under the guitar's offbeat
		null,                              // a held chord under the chops
		new[] { (1, 0.8f) },               // a pickup off the chop into the next beat
	};

	/// <summary>Each figure's trim, so the organ measures alike whichever one a song draws: at the
	/// level it measured under --levels doubling every chop.</summary>
	static readonly float[] BubbleLevels = { 1.050f, 0.945f, 0.811f, 1.071f };

	void RenderBubbleBar( List<Hit> hits, int[] tones, in Voicing organVc )
	{
		if ( hits.Count == 0 ) return;
		float ovol = _c.OrganVol * _c.OrganBalance * BubbleLevels[_organFig] * _midMul * _compTrim;
		var fig = BubbleFigures[_organFig];
		const int Six = Timing.TicksPerBeat / 4;
		if ( fig == null )
		{
			int end = 0;
			float vel = 0f;
			foreach ( var h in hits ) { end = Math.Max( end, h.Tick + h.SpanTicks ); vel += h.Vel / hits.Count; }
			Bubble( _barTick, (int)((end - _barTick) * 0.95f), vel, tones, ovol, organVc );
			return;
		}
		foreach ( var h in hits )
			foreach ( var (at, len) in fig )
				Bubble( h.Tick + at * Six, (int)(len * Six), h.Vel, tones, ovol, organVc );
	}

	void Bubble( int tick, int lenTicks, float vel, int[] tones, float ovol, in Voicing organVc )
	{
		if ( ovol <= 0f || tick < 0 ) return;
		int at = _time.TickToSample( tick ), dur = _time.SpanSamples( tick, Math.Max( 1, lenTicks ) );
		int first = _events.Count;
		foreach ( var m in tones )
		{
			var organ = Silent( ovol / tones.Length * NoteGain( vel ) );
			organ.Vibrato = _c.OrganVibrato;
			ApplyVoicing( ref organ, organVc );
			RenderPatch( at, dur, Midi( m ), organ );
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
	void PlayChop( int first, int tones, float vel, float vol )
	{
		int takes = TakesQueued( first, tones );
		var offs = new int[tones];
		var freqs = new float[tones];
		var holds = new int[tones];
		var amps = new float[tones];
		for ( int t = 0; t < takes; t++ )
		{
			int s0 = int.MaxValue;
			for ( int k = 0; k < tones; k++ ) s0 = Math.Min( s0, _events[first + k * takes + t].Start );
			if ( s0 >= _bufL.Length ) continue;
			for ( int k = 0; k < tones; k++ )
			{
				var ev = _events[first + k * takes + t];
				offs[k] = ev.Start - s0;
				freqs[k] = ev.Freq;
				holds[k] = ev.Dur;
				amps[k] = ev.P.Amp * tones / vol;
			}
			var (buf, used) = SkankGuitar.Chop( offs, freqs, holds, amps, vel, _sr, Seed( s0, tones, t ) );
			SkankGuitar.Rig( buf, used, _sr, _c.SkankCutoff, _c.SkankDrive, _c.SkankHighpass );
			Stamp( buf, used, s0, _events[first + t].P.Pan, vol * SkankLevel, SkankSend );
		}
	}

	// One bubble per take: every key of the take through one rotary cabinet.
	void PlayBubble( int first, int tones, float vol )
	{
		int takes = TakesQueued( first, tones );
		if ( takes == 0 ) return;
		int rel = (int)(0.01f * _sr) + 1;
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
			var buf = new float[end - s0 + rel];
			for ( int k = 0; k < tones; k++ )
			{
				var ev = _events[first + k * takes + t];
				// Two takes are two microphones on one rotary speaker, a quarter turn apart.
				SkankOrgan.Key( buf, ev.Start - s0, ev.Start, ev.Dur, _sr, ev.Freq, ev.P.Amp * tones / vol,
					ev.P.Vibrato, ev.P.VibDepth, t * 0.25f, Seed( ev.Start, k, t ) );
			}
			SkankOrgan.Cabinet( buf, buf.Length, _sr, _c.OrganCutoff, OrganDrive );
			Stamp( buf, buf.Length, s0, _events[first + t].P.Pan, vol * OrganLevel, OrganSend );
		}
	}

	void Stamp( float[] buf, int n, int at, float pan, float gain, float send )
	{
		StereoGains( pan, out float gL, out float gR );
		var o = Out( send );
		int end = Math.Min( _bufL.Length, at + n );
		for ( int i = Math.Max( 0, at ); i < end; i++ )
		{
			float v = buf[i - at] * gain;
			o.Add( i, v * gL, v * gR );
		}
	}

	static uint Seed( int start, int k, int take ) =>
		unchecked( (uint)start * 2654435761u ^ (uint)(k * 40503 + take * 977 + 1) * 2246822519u );
}
