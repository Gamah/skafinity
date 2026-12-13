using System;

namespace Skafinity;

// The wind leads — trumpet, trombone, sax — as additive synthesis under a spectral-envelope law.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>One wind instrument's constants (see <see cref="LeadWind"/> for the law they feed).</summary>
struct WindTone
{
	public float Attack;      // s, raised-cosine rise to full
	public float Sustain;     // level the accent falls to
	public float Release;     // s, exponential fall once the note is let go
	public float FcLo, FcHi;  // Hz, where the rolloff starts at no breath and at full breath
	public float Slope;       // dB per kHz above that corner (a bell: the fall steepens with frequency)
	public float SlopeOct;    // dB per octave above that corner (a reed: the fall stays proportional)
	public float LowCut;      // Hz, under which the bore radiates poorly
	public float LowSlope;    // dB per octave under LowCut
	public float BrightTau;   // s, how far the spectrum lags the amplitude
	public float Breath;      // band-passed noise, relative to the tone
	public float OnsetCents;  // the note starts this far flat and lips/voices onto pitch
	public float Level;       // the model's gain into the mix, measured with --levels against the kit
}

static class LeadWind
{
	/// <summary>Per instrument, indexed by <see cref="LeadModel"/> (organ and guitar unused).
	///
	/// Fitted to CC0 recordings at matching pitch: VSCO 2 CE trumpet (A♯4, D5) and tenor trombone
	/// (C4), VCSL tenor sax (A♯4, D5), each read as harmonic levels in a sustained window and
	/// per-band rise time from the onset; the corners then sit about 40% above the fit, because a
	/// lead heard through a band needs the 1–3 kHz presence a solo recording does not. The bright
	/// lag and the flat onset are half the fit's: a single note's are a player starting cold, and
	/// on every note of a line they read as a wah.</summary>
	public static readonly WindTone[] Tones =
	{
		// Trumpet: flat to the bell's corner, then a steep fall; the top lags the body by tens of ms.
		new WindTone { Attack = 0.022f, Sustain = 0.72f, Release = 0.025f, FcLo = 700f, FcHi = 3000f,
			Slope = 12.5f, LowCut = 380f, LowSlope = 6f, BrightTau = 0.022f, Breath = 0.006f,
			OnsetCents = 15f, Level = 0.827f },
		// Sax: a conical bore and a beating reed, so a long shallow tail of upper partials and air.
		new WindTone { Attack = 0.016f, Sustain = 0.75f, Release = 0.02f, FcLo = 1100f, FcHi = 3200f,
			SlopeOct = 16f, LowCut = 300f, LowSlope = 6f, BrightTau = 0.012f, Breath = 0.02f,
			OnsetCents = 9f, Level = 1.274f },
		// Trombone: the trumpet's law an octave down, with a lower, steeper corner.
		new WindTone { Attack = 0.035f, Sustain = 0.72f, Release = 0.03f, FcLo = 420f, FcHi = 1600f,
			Slope = 28f, LowCut = 450f, LowSlope = 6f, BrightTau = 0.03f, Breath = 0.005f,
			OnsetCents = 18f, Level = 1.066f },
	};

	/// <summary>How long after its start a note SPEAKS, s: its rise plus the spectrum's lag behind
	/// it. A wind that speaks sooner is heard ahead of one that speaks later from the same start.</summary>
	public static float Speak( LeadModel m ) => Tones[(int)m].Attack + Tones[(int)m].BrightTau;

	/// <summary>Harmonics are re-levelled every this many samples and ramped in between.</summary>
	const int Block = 32;
	const int MaxHarm = 48;

	/// <summary>A wind note: a sum of harmonics whose levels follow one law,
	/// <c>dB(f) = −Slope·max(0, f − fc)/1 kHz − SlopeOct·max(0, log2(f / fc))
	/// − LowSlope·max(0, log2(LowCut / f))</c>, where the
	/// corner <c>fc</c> rises from <c>FcLo</c> to <c>FcHi</c> with how hard the player is blowing.
	///
	/// That moving corner is what makes brass brass: a louder note is a BRIGHTER note, not the same
	/// spectrum scaled, and because breath follows the envelope with a lag the upper partials enter
	/// after the fundamental — the "blat" of a brass attack, which a filter envelope on a saw
	/// cannot produce because it opens every harmonic above the cutoff at once.</summary>
	public static void Render( in LeadNote n, ref LeadSynth.Out o, int sr )
	{
		var w = Tones[(int)n.Model];
		int len = o.Length;
		int atk = Math.Max( 1, (int)(w.Attack * sr) );
		double decStep = Math.Exp( -1.0 / Math.Max( 1.0, n.DecaySec * sr ) );
		double relStep = Math.Exp( -1.0 / (w.Release * sr) );
		double brStep = 1 - Math.Exp( -1.0 / (w.BrightTau * sr) );
		int onset = Math.Max( 1, (int)(0.035 * sr) );
		// The square root of TONE's ratio to its default, as the guitar lead takes it (see there).
		float tone = Math.Clamp( MathF.Sqrt( Math.Max( 0f, n.Tone ) ), 0.4f, 1.6f );
		double nyq = Math.Min( 0.45 * sr, 16000.0 );
		int nh = Math.Clamp( (int)(nyq / (n.Freq * 1.15)), 1, MaxHarm );

		var amp = new float[nh + 1];
		var step = new float[nh + 1];
		// The partials' levels are the law's; their phases are spread (Newman phases) so the
		// strong low ones never peak together. Phase is inaudible on a held tone; in phase, the
		// crest factor is not, and the master normalises on the peak.
		var pc = new double[nh + 1];
		var ps = new double[nh + 1];
		for ( int h = 1; h <= nh; h++ ) { double th = Math.PI * (h - 1) * (h - 1) / 5.0; pc[h] = Math.Cos( th ); ps[h] = Math.Sin( th ); }
		var noiseBp = LeadBiquad.BandPass( Math.Min( 0.4 * sr, (w.FcHi + n.Freq) * 1.3 ), 0.8, sr );
		uint seed = LeadSynth.Seed( n );

		// Every note is levelled to the same power at its sustained breath, so the law shapes the
		// timbre across the register without also tilting the line's loudness with pitch.
		double fcSus = (w.FcLo + (w.FcHi - w.FcLo) * w.Sustain) * tone, pow = 0;
		for ( int h = 1; h <= nh; h++ ) pow += Math.Pow( 10, Law( w, n.Freq * h, fcSus, nyq ) / 10 );
		double norm = 1 / Math.Sqrt( Math.Max( 1e-6, pow ) );

		double phase = 0, ampDecay = 1, rel = 1, breath = 0, pm = 1;
		for ( int i = 0; i < len; i++ )
		{
			// The envelope: a rise, an accent falling to the sustain, and a release past Dur.
			double env;
			if ( i < atk ) env = 0.5 - 0.5 * Math.Cos( Math.PI * i / atk );
			else { env = w.Sustain + (1 - w.Sustain) * ampDecay; ampDecay *= decStep; }
			if ( i >= n.Dur ) { rel *= relStep; env *= rel; if ( rel < 0.001 ) break; }
			breath += (env - breath) * brStep;

			if ( i % Block == 0 )
			{
				pm = LeadSynth.PitchMul( n, i, sr );
				if ( i < onset ) { double u = i / (double)onset; pm *= Math.Pow( 2.0, -w.OnsetCents * (1 - u) * (1 - u) / 1200.0 ); }
				double fc = (w.FcLo + (w.FcHi - w.FcLo) * breath) * tone;
				for ( int h = 1; h <= nh; h++ )
				{
					double db = Law( w, n.Freq * pm * h, fc, nyq );
					float target = (float)(Math.Pow( 10, db / 20 ) * env * norm);
					step[h] = (target - amp[h]) / Block;
				}
			}

			phase += 2 * Math.PI * n.Freq * pm / sr;
			if ( phase > 2 * Math.PI ) phase -= 2 * Math.PI;
			// sin(h·φ) and cos(h·φ) by the Chebyshev recurrence: one Sin/Cos per sample, not one per
			// harmonic.
			double c1 = Math.Cos( phase ), c2 = 2 * c1;
			double sPrev = 0, sCur = Math.Sin( phase ), cPrev = 1, cCur = c1, sum = 0;
			for ( int h = 1; h <= nh; h++ )
			{
				amp[h] += step[h];
				sum += amp[h] * (sCur * pc[h] + cCur * ps[h]);
				double sNext = c2 * sCur - sPrev, cNext = c2 * cCur - cPrev;
				sPrev = sCur; sCur = sNext; cPrev = cCur; cCur = cNext;
			}
			float air = noiseBp.Run( LeadSynth.Noise( ref seed ) ) * (float)(w.Breath * breath * 4);
			o.Add( i, (float)sum * w.Level + air );
		}
	}

	/// <summary>The spectral-envelope law, in dB, for a partial at <paramref name="f"/> Hz.</summary>
	static double Law( in WindTone w, double f, double fc, double nyq ) =>
		f > nyq ? -200
		: -w.Slope * Math.Max( 0, f - fc ) / 1000.0
		  - w.SlopeOct * Math.Max( 0, Math.Log2( f / fc ) )
		  - w.LowSlope * Math.Max( 0, Math.Log2( w.LowCut / f ) );
}
