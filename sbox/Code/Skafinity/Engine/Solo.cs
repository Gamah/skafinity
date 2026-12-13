using System;

namespace Skafinity;

// One voice of a song, over a range of bars: the A/B and audition path.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	/// <summary>The voice ids <see cref="RenderSolo"/> accepts. A voice is every Config volume
	/// its instruments read, so soloing it zeroes the others and leaves the seed's own volumes on
	/// it: the notes are still composed (the mix mutes by amplitude), so a solo plays exactly the
	/// notes the full song plays.</summary>
	public static readonly string[] SoloVoices = { "all", "guitar", "skank", "bass", "keys", "horns", "lead", "drums" };

	// Mix leans off: the drum-tone gain lean and every genre mix trim are 1. Set before the plan,
	// because the plan bakes both into each note's amplitude.
	bool _dry;

	/// <summary>
	/// Render <paramref name="voice"/> of a song over bars <paramref name="fromBar"/>..
	/// <paramref name="toBar"/> (1-based, inclusive), with the tail of the last bar's notes.
	///
	/// DRY skips the master bus and the room and pins the mix leans, and returns the pre-master
	/// buffers unnormalized, so two builds' renders of one voice compare at one gain: the master
	/// peak-normalizes, which would return every candidate at the same level. Not dry is the
	/// voice as the song plays it, mastered on its own.
	/// The solo is applied by zeroing volumes on <paramref name="cfg"/> itself.
	/// </summary>
	public static (float[] L, float[] R) RenderSolo( string tag, Config cfg, string voice, bool dry,
		int fromBar, int toBar )
	{
		var c = cfg ?? new Config();
		if ( voice != "all" )
		{
			float Keep( float v, params string[] ids ) => Array.IndexOf( ids, voice ) >= 0 ? v : 0f;
			c.RhythmGtrVol = Keep( c.RhythmGtrVol, "guitar" );
			c.SkankVol = Keep( c.SkankVol, "skank" );
			c.OrganVol = Keep( c.OrganVol, "skank" );
			c.BassVol = Keep( c.BassVol, "bass" );
			c.KeysVol = Keep( c.KeysVol, "keys" );
			c.HornVol = Keep( c.HornVol, "horns" );
			c.MelodyVol = Keep( c.MelodyVol, "lead" );
			c.LeadGtrVol = Keep( c.LeadGtrVol, "lead" );
			c.DrumVol = Keep( c.DrumVol, "drums" );
		}

		var g = new MusicGen( c ) { _dry = dry };
		g.ComposePlan( tag );
		var bars = g.BarTickLines();
		fromBar = Math.Clamp( fromBar, 1, bars.Length );
		toBar = Math.Clamp( toBar, fromBar, bars.Length );
		int from = g._time.TickToSample( bars[fromBar - 1] );
		int to = toBar < bars.Length ? g._time.TickToSample( bars[toBar] ) : g._bufL.Length;
		to = Math.Min( g._bufL.Length, to + (int)(SoloTail * g._sr) );
		g.RenderPitchedRange( from, to );

		float gain = dry ? 1f : g.Master();
		var l = new float[to - from];
		var r = new float[to - from];
		for ( int i = 0; i < l.Length; i++ )
		{
			l[i] = g._bufL[from + i] * gain;
			r[i] = g._bufR[from + i] * gain;
		}
		return (l, r);
	}

	/// <summary>Seconds past the last bar line a solo keeps, so its last notes decay rather than
	/// stop.</summary>
	const float SoloTail = 1.5f;
}
