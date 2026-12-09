using System;

using static Skafinity.Osc;

namespace Skafinity;

// Polysynth: two detuned saws through a four-pole low-pass, then a
// bucket-brigade chorus that puts the wet signal in phase on one side and out of phase on the
// other — width that folds back to the dry note in mono.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>What one genre's polysynth sounds like.</summary>
struct PolyTone
{
	public float Detune;     // cents between the two saws
	public float PadAttack;  // seconds, for a held (ringing) note
	public float ChorusHz;   // chorus LFO rate (0 = no chorus)
	public float Chorus;     // wet level
}

static class KeysPoly
{
	/// <summary>Chorus delay centre and sweep, seconds.</summary>
	const float ChorusDelay = 0.0035f, ChorusSweep = 0.0016f;

	/// <summary>A plucked note's attack, and the release every note gets past key-up.</summary>
	const float PluckAttack = 0.003f, ReleaseSec = 0.06f;

	/// <summary>Filter envelope depth in octaves above the cutoff, and its time constant re the
	/// note's decay.</summary>
	const float EnvOctaves = 1.5f, EnvTimeShare = 0.35f;

	const int ControlBlock = 8;

	public static int Tail( int sr ) => (int)(ReleaseSec * sr) + 1;

	/// <summary>
	/// Render one key, held for <paramref name="hold"/> samples, summing into
	/// <paramref name="L"/>/<paramref name="R"/> only within [clipFrom, clipTo). A pure function of
	/// its arguments: the chorus LFO runs on the absolute sample.
	/// </summary>
	/// <param name="decay">Seconds, the amplitude envelope's time constant.</param>
	/// <param name="sustain">Level the envelope settles at while <paramref name="ring"/>.</param>
	public static void Render( float[] L, float[] R, int sr, int start, int hold, float freq, float amp,
		double decay, float sustain, bool ring, float cutoff, float drive, in PolyTone t,
		int clipFrom, int clipTo )
	{
		int len = hold + Tail( sr );
		int end = Math.Min( Math.Min( L.Length, start + len ), clipTo );
		if ( end <= Math.Max( start, clipFrom ) || amp <= 0f ) return;

		double c = Math.Pow( 2.0, t.Detune / 2400.0 );
		double inc1 = freq / c / sr, inc2 = freq * c / sr;
		// Free-running oscillators: the start phase is a hash of the note, not zero.
		double p1 = (start * 0.000137 + freq * 0.0071) % 1.0, p2 = (p1 + 0.37) % 1.0;

		int atk = Math.Max( 1, (int)((ring ? t.PadAttack : PluckAttack) * sr) );
		double decSamp = Math.Max( 1.0, decay * sr );
		double ampStep = Math.Exp( -1.0 / decSamp ), ampDec = 1.0;
		double cutStep = Math.Exp( -1.0 / Math.Max( 1.0, decSamp * EnvTimeShare ) ), cutDec = 1.0;
		int rel = Math.Max( 1, len - hold );
		float relFrom = 1f;
		float dnorm = drive > 1f ? 1f / MathF.Tanh( drive ) : 1f;

		// Two cascaded TPT state-variable low-passes (24 dB/oct), Q of a Butterworth pair.
		float s1a = 0, s1b = 0, s2a = 0, s2b = 0, g = 0f;
		const float k1 = 1.8478f, k2 = 0.7654f;

		int dl = (int)((ChorusDelay + ChorusSweep) * sr) + 3;
		var line = new float[dl];
		// The chorus LFO as a unit phasor, started at the absolute angle of the note's first sample.
		double lfoW = 2 * Math.PI * t.ChorusHz / sr;
		double lfoC = Math.Cos( lfoW * start ), lfoS = Math.Sin( lfoW * start );
		double lfoStepC = Math.Cos( lfoW ), lfoStepS = Math.Sin( lfoW );

		for ( int i = 0; start + i < end; i++ )
		{
			float env;
			if ( i < atk ) env = (float)i / atk;
			else
			{
				env = ring ? sustain + (1f - sustain) * (float)ampDec : (float)ampDec;
				ampDec *= ampStep;
			}
			if ( i == hold ) relFrom = env;
			if ( i >= hold ) env = relFrom * Math.Max( 0f, 1f - (float)(i - hold) / rel );

			float s = 0.5f * (BlepOsc( 1, p1, inc1 ) + BlepOsc( 1, p2, inc2 ));
			p1 += inc1; if ( p1 >= 1 ) p1 -= 1;
			p2 += inc2; if ( p2 >= 1 ) p2 -= 1;

			// The cutoff moves at control rate: one coefficient per ControlBlock samples.
			if ( (i & (ControlBlock - 1)) == 0 )
			{
				double fc = Math.Min( 0.45 * sr, cutoff * Math.Pow( 2.0, EnvOctaves * cutDec ) );
				g = (float)Math.Tan( Math.PI * fc / sr );
			}
			cutDec *= cutStep;
			s = Svf( s, g, k1, ref s1a, ref s1b );
			s = Svf( s, g, k2, ref s2a, ref s2b );
			if ( drive > 1f ) s = MathF.Tanh( s * drive ) * dnorm;
			s *= env;

			float wet = 0f;
			if ( t.ChorusHz > 0f )
			{
				line[i % dl] = s;
				double d = (ChorusDelay + ChorusSweep * lfoS) * sr;
				(lfoC, lfoS) = (lfoC * lfoStepC - lfoS * lfoStepS, lfoS * lfoStepC + lfoC * lfoStepS);
				double rp = i - d;
				if ( rp >= 0 )
				{
					int r0 = (int)rp; float fr = (float)(rp - r0);
					wet = line[r0 % dl] * (1f - fr) + line[(r0 + 1) % dl] * fr;
				}
				wet *= t.Chorus;
			}
			int idx = start + i;
			if ( idx >= clipFrom )
			{
				L[idx] += (s + wet) * amp;
				R[idx] += (s - wet) * amp;
			}
		}
	}

	// One TPT state-variable low-pass step (Zavalishin's topology-preserving transform).
	static float Svf( float x, float g, float k, ref float ic1, ref float ic2 )
	{
		float a1 = 1f / (1f + g * (g + k));
		float v1 = a1 * (ic1 + g * (x - ic2));
		float v2 = ic2 + g * v1;
		ic1 = 2f * v1 - ic1;
		ic2 = 2f * v2 - ic2;
		return v2;
	}
}
