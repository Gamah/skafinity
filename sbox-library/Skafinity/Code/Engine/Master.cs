using System;
using System.Collections.Generic;

namespace Skafinity;

// Master bus: the room returns into the mix, then soft-clip, loudness and limiting. Each voice's send
// level is here too.
//
// Part of the MusicGen engine — see MusicGen.cs.

public sealed partial class MusicGen
{
	// Master: gentle soft-clip, then loudness and limiting. The mix peak is normalized to 1.0
	// BEFORE the soft-clipper so it always has headroom: a hot sustained bed (all voices flat at
	// 1.0) would otherwise saturate the tanh and swallow the drum transients. MasterDrive sets
	// how hard a peak-normalized signal hits the clipper. The Limiter then brings the song to
	// MasterLoudness under a MasterPeak ceiling, so the gain returned is 1.
	// Call only after every RenderPitchedRange window has completed.
	float Master()
	{
		int total = _bufL.Length;
		// The room returns into the mix before the master, as a reverb return does on a desk.
		var progress = Progress;
		Reverb.Process( _send, _bufL, _bufR, _room, RoomReturn, _sr,
			progress == null ? null : f => progress( PlanShare + (1 - PlanShare) * f ) );
		float rawPeak = 0f;
		for ( int i = 0; i < total; i++ )
			rawPeak = Math.Max( rawPeak, Math.Max( MathF.Abs( _bufL[i] ), MathF.Abs( _bufR[i] ) ) );
		float pre = rawPeak > 0.0001f ? _c.MasterDrive / rawPeak : _c.MasterDrive;

		for ( int i = 0; i < total; i++ )
		{
			_bufL[i] = (float)Math.Tanh( _bufL[i] * pre );
			_bufR[i] = (float)Math.Tanh( _bufR[i] * pre );
		}

		Limiter.Process( _bufL, _bufR, _sr, _c.MasterLoudness, _c.MasterPeak );
		return 1f;
	}

	/// <summary>The room's return level into the mix.</summary>
	const float RoomReturn = 1f;

	/// <summary>A song's room: decay, how bright the tail stays, pre-delay and size, each drawn
	/// from a band. Every band keeps to a room a band plays in, from a tight studio to a hall: the
	/// short end is still a space and the long end still lets one chord clear before the next.
	/// </summary>
	static Room DrawRoom( Rng rng ) => new()
	{
		Rt60 = 0.6f + 1.2f * rng.Next(),
		Bright = 4500f + 5500f * rng.Next(),
		PreDelay = 0.008f + 0.025f * rng.Next(),
		Size = 0.7f + 0.4f * rng.Next(),
	};

	/// <summary>A voice's send: its instrument's own amount, scaled by its ROOM knob (0 a quarter
	/// of it, 1 one and three quarters), the genre's mix profile and the house scale. The solo
	/// render is dry.</summary>
	float SendOf( float instrument, float knob ) => _dry ? 0f
		: instrument * (0.25f + 1.5f * Math.Clamp( knob, 0f, 1f )) * MixTrim( _prof.Mix.Reverb )
			* Math.Max( 0f, _c.MasterReverb );

	// Each instrument's send at its knob's default: what it sounds like in a room. Sustained,
	// blown and bowed-sounding parts want more than a strummed or struck one; the hats and the
	// cymbals already ring and send less than the snare and toms.
	float SnareSend => SendOf( 0.30f, _c.DrumRoom );
	float TomSend => SendOf( 0.30f, _c.DrumRoom );
	float HatSend => SendOf( 0.15f, _c.DrumRoom );
	float CymbalSend => SendOf( 0.20f, _c.DrumRoom );
	float SkankSend => SendOf( 0.35f, _c.SkankRoom );
	float OrganSend => SendOf( 0.45f, _c.OrganRoom );
	float MelodySend => SendOf( 0.40f, _c.MelodyRoom );
	float HornSend => SendOf( 0.45f, _c.HornRoom );
	float KeysSend => SendOf( 0.40f, _c.KeysRoom );
	float RhythmGtrSend => SendOf( 0.25f, _c.RhythmGtrRoom );
	float LeadGtrSend => SendOf( 0.40f, _c.LeadGtrRoom );

	/// <summary>The bus a voice writes to, at its send level.</summary>
	Bus Out( float send ) => new( _bufL, _bufR, _send, send );

	/// <summary>As <see cref="Out(float)"/>, writing only inside one render window.</summary>
	Bus Out( float send, int from, int to ) => new( _bufL, _bufR, _send, send, from, to );
}
