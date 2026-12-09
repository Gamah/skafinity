using System;

namespace Skafinity;

/// <summary>
/// The reggae organ bubble as a tonewheel organ: additive drawbars, key click, and a slow rotary
/// speaker. Pure functions over a buffer the caller owns.
///
/// A tonewheel organ has no envelope: a key connects sines that are always turning, so a note is
/// on or off and its colour is the registration. Its percussive edge is the key contacts closing
/// (the click), and its movement is the rotary speaker, not the note.
/// </summary>
static class SkankOrgan
{
	/// <summary>The drawbars, as (pitch ratio to the 8' fundamental, level): 16', 8' and 5 1/3' all
	/// the way out, then 4', 2 2/3' and 2' at 7, 6 and 5 — the round, hollow bubble registration.
	/// Each drawbar step is 3 dB, so 8 = 1, 7 = 0.7, 6 = 0.5.</summary>
	static readonly (float Ratio, float Level)[] Drawbars =
	{
		(0.5f, 1f), (1f, 1f), (1.5f, 1f), (2f, 0.7f), (3f, 0.5f), (4f, 0.35f),
	};
	/// <summary>Key contacts closing and opening: the attack and release ramps, seconds.</summary>
	const float Attack = 0.004f, Release = 0.008f;
	/// <summary>The key click: a burst of bright noise as the busbar contacts close, relative to the
	/// note, and how fast it dies.</summary>
	const float ClickLevel = 0.25f, ClickTau = 0.0018f;
	/// <summary>The rotary speaker at its slow ("chorale") speed: rotor rate, the amplitude swing as
	/// the horn turns past, and the Doppler pitch swing as a fraction of pitch.</summary>
	const float RotorHz = 0.8f, RotorAm = 0.12f, RotorFm = 0.0009f;
	/// <summary>The rotary cabinet's top end.</summary>
	const float CabHigh = 5000f;

	/// <summary>
	/// Add one key to <paramref name="dst"/> from <paramref name="at"/> for <paramref name="dur"/>
	/// samples at <paramref name="freq"/>. <paramref name="abs"/> is <paramref name="at"/>'s sample in
	/// the song: the tonewheels and the rotor turn whether or not a key is down, so their phases are
	/// a function of song time, not of the note. <paramref name="vibHz"/>/<paramref name="vibDepth"/>
	/// are the patch's delayed vibrato, applied as the pitched voices apply it.
	/// </summary>
	public static void Key( float[] dst, int at, long abs, int dur, int sr, float freq, float amp,
		float vibHz, float vibDepth, float rotorPhase, uint seed )
	{
		int atk = Math.Max( 1, (int)(Attack * sr) );
		int rel = Math.Max( 1, (int)(Release * sr) );
		int n = Math.Min( dst.Length - at, dur + rel );
		if ( n <= 0 ) return;
		float nyq = sr * 0.45f;

		int k = Drawbars.Length;
		var ph = new double[k];
		var inc = new double[k];
		var lvl = new float[k];
		float norm = 0f;
		for ( int d = 0; d < k; d++ )
		{
			double hz = freq * Drawbars[d].Ratio;
			lvl[d] = hz < nyq ? Drawbars[d].Level : 0f;
			norm += lvl[d];
			inc[d] = hz / sr;
			// The wheel's phase at song time abs, plus a fixed per-wheel offset.
			double p0 = hz * abs / sr + (WheelHash( hz ) & 0xFFFF) / 65536.0;
			ph[d] = p0 - Math.Floor( p0 );
		}
		float g = amp / Math.Max( 1e-6f, norm );

		int vibDelay = (int)(0.18f * sr), vibRamp = Math.Max( 1, (int)(0.16f * sr) );
		// The rotor as a unit phasor turned once per sample; at its rate the recurrence drifts far
		// below the output's resolution over a note.
		double rotW = 2 * Math.PI * RotorHz / sr;
		double r0 = rotW * abs + rotorPhase * 2 * Math.PI;
		double rc = Math.Cos( r0 ), rs = Math.Sin( r0 ), wc = Math.Cos( rotW ), ws = Math.Sin( rotW );
		uint s = seed * 2654435761u + 0x7F4A7C15u;
		float hpPrev = 0f, hpOut = 0f;
		float clickA = (float)Math.Exp( -1.0 / (ClickTau * sr) );
		float click = ClickLevel;
		for ( int i = 0; i < n; i++ )
		{
			float env = i < atk ? (float)i / atk : 1f;
			if ( i >= dur ) env *= 1f - (float)(i - dur) / rel;
			double rot = rs;
			double nrc = rc * wc - rs * ws; rs = rs * wc + rc * ws; rc = nrc;
			double bend = 1.0 + RotorFm * rot;
			if ( vibHz > 0f && vibDepth > 0f && i > vibDelay )
				bend *= 1.0 + vibDepth * Math.Min( 1f, (i - vibDelay) / (float)vibRamp )
					* Math.Sin( i / (double)sr * vibHz * 2 * Math.PI );
			float v = 0f;
			for ( int d = 0; d < k; d++ )
			{
				v += lvl[d] * Sine( ph[d] );
				ph[d] += inc[d] * bend;
				if ( ph[d] >= 1.0 ) ph[d] -= 1.0;
			}
			v *= (float)(1.0 + RotorAm * rot);
			// The contacts' click is broadband; a first difference keeps only its top.
			if ( click > 1e-4f )
			{
				s ^= s << 13; s ^= s >> 17; s ^= s << 5;
				float x = ((s & 0xFFFFFF) / 8388608f - 1f) * click;
				hpOut = x - hpPrev; hpPrev = x;
				v += hpOut * norm;
				click *= clickA;
			}
			dst[at + i] += v * env * g;
		}
	}

	/// <summary>The organ's amp and rotary cabinet over <c>x[0..n)</c>: a valve preamp
	/// (<paramref name="drive"/>), the organ's tone (<paramref name="tone"/> Hz, a first-order
	/// low-pass) and the cabinet's top roll-off.</summary>
	public static void Cabinet( float[] x, int n, int sr, float tone, float drive )
	{
		float nyq = sr * 0.45f;
		float tA = (float)Math.Exp( -2 * Math.PI * Math.Min( tone, nyq ) / sr );
		float dn = drive > 1f ? 1f / MathF.Tanh( drive ) : 1f;
		var lpf = SkankBiquad.LowPass( sr, Math.Min( CabHigh, nyq ), 0.707f );
		float t = 0f;
		for ( int i = 0; i < n; i++ )
		{
			float v = drive > 1f ? MathF.Tanh( x[i] * drive ) * dn : x[i];
			t = v + tA * (t - v);
			x[i] = lpf.Run( t );
		}
	}

	const int TableSize = 4096;
	/// <summary>One cycle of a sine, for the tonewheels: read with linear interpolation its error is
	/// under -100 dB, far below a tonewheel's own impurity.</summary>
	static readonly float[] SineTable = BuildSine();

	static float[] BuildSine()
	{
		var t = new float[TableSize + 1];
		for ( int i = 0; i <= TableSize; i++ ) t[i] = (float)Math.Sin( 2 * Math.PI * i / TableSize );
		return t;
	}

	static float Sine( double phase )
	{
		double x = phase * TableSize;
		int i = (int)x;
		float f = (float)(x - i);
		return SineTable[i] + f * (SineTable[i + 1] - SineTable[i]);
	}

	static uint WheelHash( double hz )
	{
		uint h = (uint)(hz * 16.0) * 2654435761u;
		h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
		return h;
	}
}
