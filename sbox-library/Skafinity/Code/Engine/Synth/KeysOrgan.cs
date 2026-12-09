using System;

namespace Skafinity;

// Tonewheel organ: additive drawbars, key click, third-harmonic percussion, a preamp that clips
// asymmetrically, and a rotary speaker.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>A registration and a speaker: what one genre's organ sounds like.</summary>
struct OrganTone
{
	/// <summary>Drawbar settings 0..8 for 16', 5⅓', 8', 4', 2⅔', 2', 1⅗', 1⅓', 1'.</summary>
	public string Drawbars;
	public float Perc;        // third-harmonic percussion level re the 8' bar (0 = off)
	public float PercDecay;   // seconds (exp time constant)
	public float Click;       // key-contact click level re the note
	public float HornHz;      // treble rotor speed
	public float DrumHz;      // bass rotor speed
}

static class KeysOrgan
{
	// Harmonic of each drawbar's footage, 16' first.
	static readonly float[] BarRatio = { 0.5f, 1.5f, 1f, 2f, 3f, 4f, 5f, 6f, 8f };

	/// <summary>Each drawbar step is 3 dB; 8 is full and 0 is off.</summary>
	static float BarGain( float d ) => d <= 0f ? 0f : MathF.Pow( 10f, (d - 8f) * 3f / 20f );

	/// <summary>The generator's top octave repeats rather than going higher: a wheel past this
	/// folds back down an octave.</summary>
	const float Foldback = 5900f;

	/// <summary>Contact bounce and release: the click's time constant and the note's tail.</summary>
	const float ClickTau = 0.0025f, ReleaseSec = 0.008f;

	/// <summary>The rotary speaker splits at this frequency: the bass rotor carries what is below,
	/// the horn what is above.</summary>
	const float CrossoverHz = 800f;

	/// <summary>Peak pitch deviation of a partial on each rotor, as a fraction of its frequency per
	/// rotor Hz (rotor radius × 2π / speed of sound).</summary>
	const float HornDoppler = 0.0028f, DrumDoppler = 0.0009f;

	/// <summary>Amplitude modulation depth of each rotor: the horn's beam sweeps past the mic, the
	/// drum's baffle is broad.</summary>
	const float HornAm = 0.28f, DrumAm = 0.10f;

	/// <summary>The preamp's bias: a tube clips one side earlier, which is where the even
	/// harmonics of a driven organ come from.</summary>
	const float Bias = 0.18f;

	/// <summary>Samples the note writes past its key-up.</summary>
	public static int Tail( int sr ) => (int)(ReleaseSec * sr) + 1;

	/// <summary>
	/// Render one key, held for <paramref name="hold"/> samples, summing into
	/// <paramref name="L"/>/<paramref name="R"/> only within [clipFrom, clipTo). A pure function of
	/// its arguments: the rotor angle is a function of the absolute sample, so notes rendered
	/// apart still turn the same speaker.
	/// </summary>
	/// <param name="bright">0..1 — pulls the upper drawbars (4' and above) out or in from the
	/// registration's own setting, which sits at 0.44.</param>
	public static void Render( float[] L, float[] R, int sr, int start, int hold, float freq, float amp,
		float drive, float bright, in OrganTone t, int clipFrom, int clipTo )
	{
		int len = hold + Tail( sr );
		int end = Math.Min( Math.Min( L.Length, start + len ), clipTo );
		if ( end <= Math.Max( start, clipFrom ) || amp <= 0f ) return;

		var f = new double[10];
		var g = new float[10];
		var horn = new bool[10];
		int n = 0;
		float pull = (bright - 0.44f) * 8f;
		double norm = 0;
		for ( int b = 0; b < 9 && b < t.Drawbars.Length; b++ )
		{
			float d = t.Drawbars[b] - '0';
			if ( b >= 3 ) d = Math.Clamp( d + pull, 0f, 8f );
			float gain = BarGain( d );
			if ( gain <= 0f ) continue;
			double hz = freq * BarRatio[b];
			while ( hz > Foldback ) hz *= 0.5;
			f[n] = hz / sr; g[n] = gain; horn[n] = hz > CrossoverHz; n++;
			norm += gain * gain;
		}
		float scale = norm > 0 ? (float)(0.7 / Math.Sqrt( norm )) : 0f;
		// Percussion is its own partial on the third harmonic: it decays while the bars sustain.
		double percF = freq * 3.0 / sr;
		float perc = t.Perc * BarGain( t.Drawbars.Length > 2 ? t.Drawbars[2] - '0' : 8 ) * scale;
		double percStep = Math.Exp( -1.0 / Math.Max( 1.0, t.PercDecay * sr ) ), percEnv = 1.0;
		bool percHorn = freq * 3f > CrossoverHz;

		double hornW = 2 * Math.PI * t.HornHz / sr, drumW = 2 * Math.PI * t.DrumHz / sr;
		// The phase deviation that a rotor's Doppler shift integrates to, per unit of partial
		// frequency: Δf/f = k·rotorHz, so the phase swings by k·f/sr / ω_rotor.
		double hornPm = t.HornHz > 0f ? HornDoppler * t.HornHz / hornW : 0;
		double drumPm = t.DrumHz > 0f ? DrumDoppler * t.DrumHz / drumW : 0;

		float dnorm = drive > 1f ? 1f / (MathF.Tanh( drive * (1f + Bias) ) - MathF.Tanh( drive * Bias )) : 1f;
		float dcOff = drive > 1f ? MathF.Tanh( drive * Bias ) : 0f;
		float xo = 1f - MathF.Exp( -2f * MathF.PI * CrossoverHz / sr );
		float dcA = 1f - MathF.Exp( -2f * MathF.PI * 20f / sr );
		float lo = 0f, dc = 0f;
		float clickStep = MathF.Exp( -1f / (ClickTau * sr) ), click = t.Click * (0.5f + bright);
		float clickEnv = 0f;
		uint noise = unchecked( (uint)start * 2654435761u ^ (uint)(freq * 977f) ) | 1u;
		float hpPrev = 0f, clickHp = 1f - MathF.Exp( -2f * MathF.PI * 1000f / sr );
		int atk = Math.Max( 1, (int)(0.001f * sr) ), rel = Math.Max( 1, len - hold );

		// The rotors as unit phasors, started at the absolute angle of the note's first sample.
		double hornC = Math.Cos( hornW * start ), hornS = Math.Sin( hornW * start );
		double drumC = Math.Cos( drumW * start ), drumS = Math.Sin( drumW * start );
		double hornStepC = Math.Cos( hornW ), hornStepS = Math.Sin( hornW );
		double drumStepC = Math.Cos( drumW ), drumStepS = Math.Sin( drumW );
		for ( int i = 0; start + i < end; i++ )
		{
			double hornPh = hornPm * hornS, drumPh = drumPm * drumS;
			double tsec = i;
			float s = 0f;
			for ( int k = 0; k < n; k++ )
			{
				double ph = f[k] * tsec;
				ph += (horn[k] ? hornPh : drumPh) * f[k];
				s += g[k] * MathF.Sin( (float)(2 * Math.PI * (ph - Math.Floor( ph ))) );
			}
			s *= scale;
			if ( perc > 0f )
			{
				double ph = percF * tsec + (percHorn ? hornPh : drumPh) * percF;
				s += perc * (float)percEnv * MathF.Sin( (float)(2 * Math.PI * (ph - Math.Floor( ph ))) );
				percEnv *= percStep;
			}

			// Key contacts: a burst at key-down and a smaller one at key-up.
			if ( i == 0 ) clickEnv = click;
			else if ( i == hold ) clickEnv = click * 0.5f;
			if ( clickEnv > 1e-5f )
			{
				noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
				float w = (noise & 0xFFFFFF) / 8388608f - 1f;
				hpPrev += clickHp * (w - hpPrev);
				s += (w - hpPrev) * clickEnv;
				clickEnv *= clickStep;
			}

			float env = i < atk ? (float)i / atk : 1f;
			if ( i >= hold ) env *= Math.Max( 0f, 1f - (float)(i - hold) / rel );
			s *= env;

			if ( drive > 1f ) s = (MathF.Tanh( drive * (s + Bias) ) - dcOff) * dnorm;
			dc += dcA * (s - dc);
			s -= dc;

			lo += xo * (s - lo);
			float hi = s - lo;
			// Two mics a quarter-turn apart: each hears the rotors' beams sweep past at its own phase.
			float l = lo * (1f + DrumAm * (float)drumC) + hi * (1f + HornAm * (float)hornC);
			float r = lo * (1f + DrumAm * (float)drumS) + hi * (1f + HornAm * (float)hornS);
			// Advance both rotors by one sample.
			(hornC, hornS) = (hornC * hornStepC - hornS * hornStepS, hornS * hornStepC + hornC * hornStepS);
			(drumC, drumS) = (drumC * drumStepC - drumS * drumStepS, drumS * drumStepC + drumC * drumStepS);
			int idx = start + i;
			if ( idx >= clipFrom )
			{
				L[idx] += l * amp;
				R[idx] += r * amp;
			}
		}
	}
}
