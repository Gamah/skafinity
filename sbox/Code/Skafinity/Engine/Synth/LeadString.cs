using System;

namespace Skafinity;

// The lead guitar — a plucked-string waveguide into an amp and a speaker cabinet.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>A genre's lead rig: how the string is picked and heard, and the amp it plugs into.</summary>
struct LeadRig
{
	public bool Synth;        // the genre's lead is a synth, not a guitar: the rig is not read
	public float T60;         // s, how long the fundamental rings (the loop filter shortens the partials above it)
	public float DampHz;      // the frequency that rings half as long as the fundamental
	public float PickBright;  // 0–1, how hard and near the bridge the pick strikes
	public float Pickup;      // pickup position as a fraction of the string from the bridge
	public float GainBase;    // preamp gain at DISTORTION = 0
	public float GainPerDrive;// preamp gain per unit of the DISTORTION knob
	public float Bias;        // asymmetry of the clipper (even harmonics)
	public float TightHz;     // high-pass before the clipper: what a boost pedal does to the lows
	public float MidHz, MidDb;// the tone stack's one move
	public float CabHz;       // the cabinet's top end at TONE's default
	public float Level;       // the rig's gain into the mix, measured with --levels against the kit
}

static class LeadString
{
	/// <summary>Indexed by genre; ska's lead is a horn, pop's a synth. Rock and punk drive a
	/// crunch amp, metal a high-gain one with the mids pushed (a scooped solo vanishes under a
	/// scooped rhythm, which owns the band either side of the dip), country an amp at the edge of breakup and a
	/// brighter pick and pickup than the others. Every cabinet closes near 4–5 kHz: a lead sits in
	/// the mids, and the top of a bare string reads as twang in a mix.</summary>
	public static readonly LeadRig[] Rigs =
	{
		/* ska (unused) */ default,
		/* rock    */ new LeadRig { T60 = 6f, DampHz = 1800f, PickBright = 0.4f, Pickup = 0.25f,
			GainBase = 6f, GainPerDrive = 3f, Bias = 0.25f, TightHz = 150f, MidHz = 800f, MidDb = 3f,
			CabHz = 4200f, Level = 0.523f },
		/* country */ new LeadRig { T60 = 5f, DampHz = 2600f, PickBright = 0.55f, Pickup = 0.16f,
			GainBase = 3f, GainPerDrive = 0.4f, Bias = 0.1f, TightHz = 100f, MidHz = 2800f, MidDb = 3f,
			CabHz = 5000f, Level = 0.647f },
		/* metal   */ new LeadRig { T60 = 6f, DampHz = 1800f, PickBright = 0.45f, Pickup = 0.22f,
			GainBase = 20f, GainPerDrive = 6f, Bias = 0.2f, TightHz = 200f, MidHz = 800f, MidDb = 4f,
			CabHz = 4200f, Level = 0.521f },
		/* punk    */ new LeadRig { T60 = 5f, DampHz = 1800f, PickBright = 0.45f, Pickup = 0.22f,
			GainBase = 4f, GainPerDrive = 2f, Bias = 0.3f, TightHz = 150f, MidHz = 1200f, MidDb = 3f,
			CabHz = 4200f, Level = 0.590f },
		/* pop     */ new LeadRig { Synth = true },
	};

	/// <summary>The fretting hand lifting off: the string is damped this fast once the note ends.</summary>
	public const float ReleaseSec = 0.008f;

	const float PickupComb = 0.5f;

	/// <summary>A plucked string (extended Karplus–Strong): a delay line one period long whose loop
	/// filter loses the top faster than the bottom, excited by a pick-shaped burst, read through a
	/// pickup, then clipped and filtered as an amp and a cabinet.
	///
	/// The pitch is the delay length, read with a cubic interpolator, so a bend is the string
	/// itself being stretched — its partials stay harmonic and it keeps ringing through the bend,
	/// which a bent oscillator under a filter envelope does not.</summary>
	public static void Render( in LeadNote n, ref LeadSynth.Out o, int sr )
	{
		var rig = Rigs[Math.Clamp( n.Genre, 0, Rigs.Length - 1 )];
		int len = o.Length;
		double maxDelay = sr / (n.Freq * LeadSynth.MinPitchMul( n ) * 0.98);
		int size = 1;
		while ( size < maxDelay + 8 ) size <<= 1;
		int mask = size - 1;
		var line = new float[size];

		// The pick: a burst one period long, low-passed by how soft the pick is, and combed by
		// where it strikes (a pluck at 1/k of the string cannot excite the k-th harmonic).
		int period = Math.Max( 2, (int)(sr / n.Freq) );
		var burst = new float[period];
		uint seed = LeadSynth.Seed( n );
		float lp = 0, a = 0.15f + 0.8f * rig.PickBright, mean = 0;
		for ( int k = 0; k < period; k++ ) { lp += a * (LeadSynth.Noise( ref seed ) - lp); burst[k] = lp; }
		int pickAt = Math.Max( 1, (int)(period * (0.5f - 0.38f * rig.PickBright)) );
		for ( int k = period - 1; k >= pickAt; k-- ) burst[k] -= burst[k - pickAt];
		for ( int k = 0; k < period; k++ ) mean += burst[k];
		mean /= period;
		float peak = 1e-6f;
		for ( int k = 0; k < period; k++ ) { burst[k] -= mean; peak = Math.Max( peak, Math.Abs( burst[k] ) ); }

		// Loop loss per pass, from the ring time. The loop filter is a one-pole low-pass set so a
		// partial at DampHz rings half as long as the fundamental, T60(F) = T60 / (1 + (F/DampHz)^2)
		// at that point: a law in Hz, so the string sounds the same at any sample rate and pitch.
		// Its phase delay at the fundamental comes off the line so the string stays in tune.
		double lossHeld = Math.Pow( 10, -3 / (rig.T60 * n.Freq) );
		double lossOff = Math.Pow( 10, -3 / (ReleaseSec * 3 * n.Freq) );
		double wd = 2 * Math.PI * Math.Min( rig.DampHz, 0.4 * sr ) / sr;
		double g2 = lossHeld * lossHeld, cw = Math.Cos( wd );
		double q = 1 - g2 * cw;
		double pole = (q - Math.Sqrt( Math.Max( 0, q * q - (1 - g2) * (1 - g2) ) )) / (1 - g2);
		double w0 = 2 * Math.PI * n.Freq / sr;
		double lag = Math.Atan2( pole * Math.Sin( w0 ), 1 - pole * Math.Cos( w0 ) ) / w0;

		// TONE moves the cabinet by the square root of its ratio to the default: the knob's floor
		// (500 Hz, a fifth of the default) then still leaves the top near 1.9 kHz. Taken linearly it
		// closed the cab under 1 kHz, below where a lead is heard over the band at all.
		float tone = Math.Clamp( MathF.Sqrt( Math.Max( 0f, n.Tone ) ), 0.45f, 1.75f );
		float gain = rig.GainBase + rig.GainPerDrive * Math.Max( 0f, n.Drive );
		var tight = LeadBiquad.HighPass( rig.TightHz, 0.6, sr );
		var mid = LeadBiquad.Peak( rig.MidHz, 0.8, rig.MidDb, sr );
		var cabLo = LeadBiquad.HighPass( 85, 0.8, sr );
		var cabRes = LeadBiquad.Peak( 110, 1.2, 3, sr );
		var cabHi1 = LeadBiquad.LowPass( rig.CabHz * tone, 0.75, sr );
		var cabHi2 = LeadBiquad.LowPass( rig.CabHz * tone * 1.15, 0.6, sr );
		float bias = rig.Bias, biasOff = MathF.Tanh( bias );
		float norm = 1f / MathF.Tanh( Math.Max( 1f, gain * 0.5f ) );

		int w = 0;
		double loopLp = 0;
		double env = 1;
		double relStep = Math.Exp( -1.0 / (ReleaseSec * sr) );
		for ( int i = 0; i < len; i++ )
		{
			// At least 2.5 samples, so the interpolator never reads the sample about to be written.
			double d = Math.Max( 2.5, sr / (n.Freq * LeadSynth.PitchMul( n, i, sr )) - lag );
			// Read the line d samples behind the write head (cubic Hermite).
			double rp = w - d;
			int i1 = (int)Math.Floor( rp );
			float f = (float)(rp - i1);
			float y0 = line[(i1 - 1) & mask], y1 = line[i1 & mask], y2 = line[(i1 + 1) & mask], y3 = line[(i1 + 2) & mask];
			float r = y1 + f * (0.5f * (y2 - y0) + f * (y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3
				+ f * (0.5f * (y3 - y0) + 1.5f * (y1 - y2))));
			double loss = i < n.Dur ? lossHeld : lossOff;
			loopLp = (1 - pole) * r + pole * loopLp;
			float s = (float)(loss * loopLp);
			if ( i < period ) s += burst[i] / peak;
			line[w & mask] = s;

			// The pickup hears the string at one point, which combs the partials whose node sits under
			// it; the coil also hears the string either side, so the comb is not a full cancellation.
			int tap = Math.Max( 1, (int)(rig.Pickup * d) );
			float pick = s - PickupComb * line[(w - tap) & mask];
			w++;

			float x = tight.Run( pick );
			x = (MathF.Tanh( x * gain + bias ) - biasOff) * norm;
			x = mid.Run( x );
			x = cabHi2.Run( cabHi1.Run( cabRes.Run( cabLo.Run( x ) ) ) );
			if ( i >= n.Dur ) { env *= relStep; if ( env < 0.001 ) break; }
			o.Add( i, x * (float)env * rig.Level );
		}
	}
}
