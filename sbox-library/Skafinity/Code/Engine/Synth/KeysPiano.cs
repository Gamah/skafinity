using System;

namespace Skafinity;

// Upright piano: a modal string. Each partial is two decaying sinusoids — the unison strings
// beating against each other — over a stretched (inharmonic) series, struck by a felt hammer
// and stopped by a damper.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>What one genre's piano sounds like.</summary>
struct PianoTone
{
	public float Detune;   // cents between the unison strings (a honky-tonk is tuned apart)
	public float Thump;    // soundboard knock level re the note
}

static class KeysPiano
{
	/// <summary>Inharmonicity at A4 and how fast it grows up the keyboard (it doubles every
	/// <see cref="BOctave"/> semitones): f_k = k·f0·√(1 + B·k²).</summary>
	const double BA4 = 0.0006, BOctave = 9.6;

	/// <summary>The hammer's roll-off in dB per octave of partial number: hard at full velocity,
	/// soft at none. It sets brightness more than level, the way a played piano does.</summary>
	const float SlopeHard = 7f, SlopeSoft = 16f;

	/// <summary>Felt low-pass on the strike (fourth-order), Hz at full hardness: a soft blow
	/// barely excites the top of the series at all.</summary>
	const float HammerHz = 3500f;

	/// <summary>The soundboard radiates the lowest partials weakly (a second-order high-pass).</summary>
	const float RadiationHz = 340f;

	/// <summary>The hammer strikes at this fraction of the string, so the partials at multiples of
	/// its reciprocal are barely excited; the hammer's width keeps the notch narrow.</summary>
	const float StrikeAt = 1f / 9f, NotchWidth = 0.06f;

	/// <summary>Two-stage decay, dB per second: a prompt sound with the strings in phase, then an
	/// aftersound once they have drifted apart. Both rise with frequency.</summary>
	const float PromptDb = 12f, PromptDbPerKHz = 60f, AfterDb = 1f, AfterDbPerKHz = 6f;

	/// <summary>Share of each partial in the prompt sound; the rest is the aftersound.</summary>
	const float PromptShare = 0.88f;

	/// <summary>Damper time constant at the bottom of the series; higher partials stop faster.</summary>
	const float DamperTau = 0.07f;

	static double Notch( int k )
	{
		double d = Math.Abs( k * StrikeAt - Math.Round( k * StrikeAt ) ) / NotchWidth;
		return 0.08 + 0.92 * Math.Min( 1.0, d * d );
	}

	const int MaxPartials = 28;
	const float TopHz = 9000f;

	/// <summary>Samples the note writes past its key-up, while the damper stops it.</summary>
	public static int Tail( int sr ) => (int)(DamperTau * 5f * sr);

	/// <summary>
	/// Render one key, held for <paramref name="hold"/> samples, summing into
	/// <paramref name="L"/>/<paramref name="R"/> only within [clipFrom, clipTo). A pure function of
	/// its arguments.
	/// </summary>
	/// <param name="vel">0..1 strike strength: the hammer's hardness.</param>
	/// <param name="bright">0..1 voicing of the hammers.</param>
	public static void Render( float[] L, float[] R, int sr, int start, int hold, int midi, float freq,
		float amp, float vel, float bright, in PianoTone t, int clipFrom, int clipTo )
	{
		int len = hold + Tail( sr );
		int end = Math.Min( Math.Min( L.Length, start + len ), clipTo );
		if ( end <= Math.Max( start, clipFrom ) || amp <= 0f ) return;

		double B = BA4 * Math.Pow( 2.0, (midi - 69) / BOctave );
		float hard = Math.Clamp( 0.35f + 0.45f * vel + 0.4f * (bright - 0.44f), 0f, 1f );
		float slope = SlopeSoft + (SlopeHard - SlopeSoft) * hard;
		float hammer = HammerHz * (0.3f + 0.7f * hard);
		double split = Math.Pow( 2.0, t.Detune / 2400.0 );

		int K = Math.Min( MaxPartials, (int)(Math.Min( TopHz, 0.45f * sr ) / freq) );
		// Per partial: two phasors (re, im) and their per-sample rotation × decay.
		var re = new double[2 * K]; var im = new double[2 * K];
		var cr = new double[2 * K]; var ci = new double[2 * K];
		var damp = new double[K];
		double norm = 0;
		int live = 0;
		for ( int k = 1; k <= K; k++ )
		{
			double fk = k * freq * Math.Sqrt( 1 + B * k * k );
			if ( fk > 0.45 * sr ) break;
			double rad = fk * fk / (fk * fk + RadiationHz * RadiationHz);
			double a = Math.Pow( k, -slope / 6.0206 ) * rad / (1 + Math.Pow( fk / hammer, 4 ))
				* Notch( k );
			// The series ends where the hammer has stopped exciting it.
			if ( k > 1 && a * a < norm * 1e-4 ) break;
			norm += a * a;
			double khz = fk / 1000.0;
			for ( int s = 0; s < 2; s++ )
			{
				double db = s == 0 ? PromptDb + PromptDbPerKHz * khz : AfterDb + AfterDbPerKHz * khz;
				double r = Math.Pow( 10, -db / 20.0 / sr );
				double w = 2 * Math.PI * fk * (s == 0 ? 1 / split : split) / sr;
				int j = 2 * (k - 1) + s;
				double share = s == 0 ? PromptShare : 1 - PromptShare;
				// Partials start at a hashed phase so a chord's notes do not all peak together.
				double ph = (k * 0.618034 + midi * 0.1234) % 1.0 * 2 * Math.PI;
				re[j] = a * share * Math.Cos( ph ); im[j] = a * share * Math.Sin( ph );
				cr[j] = r * Math.Cos( w ); ci[j] = r * Math.Sin( w );
			}
			damp[k - 1] = Math.Exp( -1.0 / (DamperTau / (1 + fk / 2000.0) * sr) );
			live = k;
		}
		if ( live == 0 ) return;
		float scale = (float)(0.8 / Math.Sqrt( norm ));
		int atk = Math.Max( 1, (int)(0.002f * sr) );

		// The hammer's felt and the soundboard's knock: a short band of noise and a low thud.
		uint noise = unchecked( (uint)start * 2246822519u ^ (uint)midi * 3266489917u ) | 1u;
		float nEnv = 0.05f + 0.1f * hard, nStep = MathF.Exp( -1f / (0.003f * sr) );
		float bpLo = 0f, bpLo2 = 0f, bpA = 1f - MathF.Exp( -2f * MathF.PI * 2500f / sr );
		float bpB = 1f - MathF.Exp( -2f * MathF.PI * 600f / sr );
		double thW = 2 * Math.PI * 95.0 / sr;
		float thump = t.Thump * (0.5f + 0.5f * vel), thStep = MathF.Exp( -1f / (0.035f * sr) );

		for ( int i = 0; start + i < end; i++ )
		{
			if ( i == hold )
				for ( int k = 0; k < live; k++ )
					for ( int s = 0; s < 2; s++ )
					{
						int j = 2 * k + s;
						cr[j] *= damp[k]; ci[j] *= damp[k];
					}
			double sum = 0;
			for ( int j = 0; j < 2 * live; j++ )
			{
				double x = re[j], y = im[j];
				re[j] = x * cr[j] - y * ci[j];
				im[j] = x * ci[j] + y * cr[j];
				sum += y;
			}
			float v = (float)sum * scale;
			if ( i < atk ) v *= (float)i / atk;

			if ( nEnv > 1e-5f || thump > 1e-5f )
			{
				noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
				float w = (noise & 0xFFFFFF) / 8388608f - 1f;
				bpLo += bpA * (w - bpLo);
				bpLo2 += bpB * (bpLo - bpLo2);
				v += (bpLo - bpLo2) * nEnv;
				nEnv *= nStep;
				v += thump * MathF.Sin( (float)(thW * i) );
				thump *= thStep;
			}
			// A struck string's tail is all decay: once the damper has had its time, stop.
			if ( i > hold && (i & 255) == 0 )
			{
				double e = 0;
				for ( int j = 0; j < 2 * live; j++ ) e += Math.Abs( re[j] ) + Math.Abs( im[j] );
				if ( e * scale < 1e-3 ) break;
			}
			int idx = start + i;
			if ( idx >= clipFrom )
			{
				L[idx] += v * amp;
				R[idx] += v * amp;
			}
		}
	}
}
