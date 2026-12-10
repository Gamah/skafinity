using System;

using static Skafinity.Osc;

namespace Skafinity;

// Pop's synthesisers: an analog-style bass, a monophonic lead and a supersaw for the pad and the
// arp. Each oscillator drifts a few cents on its own slow random walk, and every voice runs
// through one transistor-ladder low-pass.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>One pop synth patch. Waves are mixed as levels, so a patch is a recipe, not a switch.</summary>
struct PopTone
{
	public float Saw, Pulse, Sub;   // levels: saws, a pulse, a sine an octave under
	public float Width;             // pulse duty, 0..0.5
	public int Voices;              // saws per note (1 = a pair detuned by Detune)
	public float Detune;            // cents, the outermost saw from the note
	public float Spread;            // 0..1, how far the saws pan from centre
	public float Cutoff;            // Hz at TONE = 1
	public float EnvOct, EnvSec;    // filter envelope: octaves above the cutoff, and its decay
	public float Reso;              // ladder feedback, 0..4 (4 self-oscillates)
	public float Drive;             // into the ladder; 1 = clean
	public float Attack, Decay, Sustain, Release; // seconds / level
	public float Glide;             // seconds from the previous note's pitch
	public float VibHz, VibCents, VibDelay; // delayed vibrato
	public float Drift;             // cents, each oscillator's slow wander
	public float Level;             // output trim, so every patch of a part measures alike under --levels
}

static class PopSynth
{
	const int MaxVoices = 9;

	/// <summary>Samples a note held <paramref name="hold"/> sounds for, its release included.</summary>
	public static int Length( int hold, in PopTone t, int sr ) => hold + Math.Max( 1, (int)(t.Release * sr) );

	/// <summary>Add one note into <paramref name="o"/>. <paramref name="tone"/>
	/// scales the cutoff (1 = the patch as written); <paramref name="vel"/> 0..1 opens the filter
	/// envelope. <paramref name="fromFreq"/> &gt; 0 glides in from that pitch.</summary>
	public static void Render( Bus o, int sr, int start, int hold, float freq, float amp,
		float vel, float tone, float pan, float fromFreq, in PopTone t, uint seed )
	{
		int rel = Math.Max( 1, (int)(t.Release * sr) );
		int end = Math.Min( o.Length, start + Length( hold, t, sr ) );
		if ( end <= start || amp <= 0f ) return;
		amp *= t.Level;

		int nv = Math.Clamp( t.Voices, 1, MaxVoices );
		int saws = nv == 1 ? 2 : nv;
		var ph = new double[saws + 2];
		var off = new float[saws];     // cents from the note
		var gl = new float[saws];
		var gr = new float[saws];
		var drift = new float[saws + 2];
		var incs = new double[saws];
		double baseIncNow = 0;
		var driftV = new float[saws + 2];
		uint s = seed | 1u;
		for ( int k = 0; k < saws + 2; k++ ) ph[k] = Rand( ref s );
		for ( int k = 0; k < saws; k++ )
		{
			float x = saws == 1 ? 0f : k / (float)(saws - 1) * 2f - 1f;   // -1..1 across the stack
			off[k] = t.Detune * x;
			StereoGains( pan + t.Spread * x * (k % 2 == 0 ? 1f : -1f), out gl[k], out gr[k] );
		}
		StereoGains( pan, out float cl, out float cr );
		float sawNorm = 1f / MathF.Sqrt( saws );

		int atk = Math.Max( 1, (int)(t.Attack * sr) );
		float decStep = (float)Math.Exp( -1.0 / Math.Max( 1.0, t.Decay * sr ) );
		float envStep = (float)Math.Exp( -1.0 / Math.Max( 1.0, t.EnvSec * sr ) );
		float envOct = t.EnvOct * (0.4f + 0.6f * Math.Clamp( vel, 0f, 1f ));
		float glideStep = t.Glide > 0f && fromFreq > 0f ? (float)Math.Exp( -1.0 / (t.Glide * sr) ) : 0f;
		float glideOct = glideStep > 0f ? MathF.Log2( fromFreq / freq ) : 0f;
		int vibDelay = (int)(t.VibDelay * sr), vibRamp = Math.Max( 1, (int)(0.3f * sr) );
		double vibW = 2 * Math.PI * t.VibHz / sr;
		// The drift's walk: a random target every 50 ms, slewed toward at about 2 Hz.
		int driftEvery = Math.Max( 1, sr / 20 );
		float driftSlew = 1f - (float)Math.Exp( -2 * Math.PI * 2.0 / sr );

		float ampDec = 1f, envDec = 1f, relFrom = 0f, lvl = 0f;
		var left = new Ladder();
		var right = new Ladder();
		bool stereo = t.Spread > 0f && saws > 1;
		float G = 0, B = 0;
		float k4 = Math.Clamp( t.Reso, 0f, 3.9f );
		float dnorm = t.Drive > 1f ? 1f / MathF.Tanh( t.Drive ) : 1f;
		float baseCut = t.Cutoff * tone;

		for ( int i = 0; start + i < end; i++ )
		{
			// Envelope: linear attack, exponential decay to sustain, linear release.
			if ( i < atk ) lvl = (float)i / atk;
			else { lvl = t.Sustain + (1f - t.Sustain) * ampDec; ampDec *= decStep; }
			if ( i == hold ) relFrom = lvl;
			if ( i >= hold ) lvl = relFrom * Math.Max( 0f, 1f - (float)(i - hold) / rel );

			if ( i % driftEvery == 0 )
				for ( int k = 0; k < drift.Length; k++ ) driftV[k] = (Rand( ref s ) * 2f - 1f) * t.Drift;
			float bend = glideOct;
			glideOct *= glideStep;
			if ( t.VibCents > 0f && i > vibDelay )
				bend += t.VibCents / 1200f * Math.Min( 1f, (i - vibDelay) / (float)vibRamp )
					* (float)Math.Sin( vibW * i );

			// Pitch moves only by drift, vibrato and glide, all far slower than 8 samples, so each
			// oscillator's increment is recomputed at the rate the ladder's cutoff is.
			bool repitch = (i & 7) == 0;
			float saw = 0f, sl = 0f, sr2 = 0f;
			for ( int k = 0; k < saws; k++ )
			{
				drift[k] += (driftV[k] - drift[k]) * driftSlew;
				if ( repitch ) incs[k] = freq * Math.Pow( 2.0, bend + (off[k] + drift[k]) / 1200.0 ) / sr;
				double inc = incs[k];
				float v = BlepOsc( 1, ph[k], inc ) * sawNorm;
				ph[k] += inc; if ( ph[k] >= 1 ) ph[k] -= 1;
				sl += v * gl[k]; sr2 += v * gr[k];
				saw += v;
			}
			if ( repitch ) baseIncNow = freq * Math.Pow( 2.0, bend + drift[saws] / 1200.0 ) / sr;
			double baseInc = baseIncNow;
			float pulse = 0f;
			if ( t.Pulse > 0f )
			{
				double p = ph[saws], w = Math.Clamp( t.Width, 0.05f, 0.5f );
				pulse = (p < w ? 1f : -1f) + PolyBlep( p, baseInc );
				double q = p - w; if ( q < 0 ) q += 1;
				pulse -= PolyBlep( q, baseInc );
				pulse += (float)(2 * w - 1);  // DC
				ph[saws] += baseInc; if ( ph[saws] >= 1 ) ph[saws] -= 1;
			}
			float sub = 0f;
			if ( t.Sub > 0f )
			{
				sub = MathF.Sin( (float)(ph[saws + 1] * 2 * Math.PI) );
				ph[saws + 1] += baseInc * 0.5; if ( ph[saws + 1] >= 1 ) ph[saws + 1] -= 1;
			}

			// The ladder's cutoff, updated every 8 samples.
			if ( (i & 7) == 0 )
			{
				float fc = Math.Min( 0.42f * sr, baseCut * MathF.Pow( 2f, envOct * envDec ) );
				float g = MathF.Tan( MathF.PI * fc / sr );
				G = g / (1f + g); B = 1f / (1f + g);
			}
			envDec *= envStep;

			// The stack is filtered per side when it is spread, so its width survives the ladder.
			float rest = t.Pulse * pulse + t.Sub * sub;
			float drv = t.Drive > 1f ? t.Drive : 1f;
			float yl, yr;
			if ( stereo )
			{
				yl = left.Run( (t.Saw * sl * 0.5f + rest * cl * 0.5f) * drv, G, B, k4, t.Drive, dnorm );
				yr = right.Run( (t.Saw * sr2 * 0.5f + rest * cr * 0.5f) * drv, G, B, k4, t.Drive, dnorm );
			}
			else
			{
				float y = left.Run( (t.Saw * saw + rest) * drv, G, B, k4, t.Drive, dnorm ) * 0.5f;
				yl = y * cl; yr = y * cr;
			}
			int idx = start + i;
			float a = amp * lvl;
			o.Add( idx, yl * a, yr * a );
		}
	}

	/// <summary>A four-pole transistor ladder in zero-delay-feedback form, saturating at its input.</summary>
	struct Ladder
	{
		float s1, s2, s3, s4;

		public float Run( float x, float G, float B, float k, float drive, float dnorm )
		{
			float G2 = G * G, G4 = G2 * G2;
			float S = G2 * G * B * s1 + G2 * B * s2 + G * B * s3 + B * s4;
			float y4 = (G4 * x + S) / (1f + k * G4);
			float u = x - k * y4;
			if ( drive > 1f ) u = MathF.Tanh( u ) * dnorm;
			float y = Stage( u, G, ref s1 );
			y = Stage( y, G, ref s2 );
			y = Stage( y, G, ref s3 );
			y = Stage( y, G, ref s4 );
			return y * (1f + 0.5f * k);   // the passband loss under feedback
		}
	}

	static float Stage( float x, float G, ref float st )
	{
		float v = (x - st) * G;
		float y = v + st;
		st = y + v;
		return y;
	}

	static float Rand( ref uint s )
	{
		s ^= s << 13; s ^= s >> 17; s ^= s << 5;
		return (s & 0xFFFFFF) / 16777216f;
	}
}

/// <summary>Pop's patches, two per part; a song draws one of each. Level holds each patch to its
/// part's level against the kit under --levels, so the draw changes the sound and not the mix.</summary>
static class PopTones
{
	public static readonly PopTone[] Bass =
	{
		// Plucky: two saws over a sine sub, the filter snapping shut on each note.
		new() { Level = 3.163f, Saw = 1f, Sub = 0.7f, Voices = 1, Detune = 6f, Cutoff = 260f, EnvOct = 3.2f, EnvSec = 0.09f,
			Reso = 1.2f, Drive = 1.6f, Attack = 0.002f, Decay = 0.35f, Sustain = 0.55f, Release = 0.03f, Drift = 2f },
		// Round: a pulse over the sub, resonant, gliding between notes played legato.
		new() { Level = 2.164f, Pulse = 0.9f, Width = 0.35f, Sub = 0.9f, Cutoff = 420f, EnvOct = 1.6f, EnvSec = 0.18f,
			Reso = 2.2f, Drive = 1.2f, Attack = 0.004f, Decay = 0.6f, Sustain = 0.75f, Release = 0.05f,
			Glide = 0.03f, Drift = 1.5f },
	};

	public static readonly PopTone[] Pad =
	{
		new() { Level = 2.411f, Saw = 1f, Voices = 7, Detune = 22f, Spread = 0.8f, Cutoff = 2600f, EnvOct = 0.6f, EnvSec = 1.2f,
			Reso = 0.4f, Attack = 0.25f, Decay = 1.5f, Sustain = 0.8f, Release = 0.5f, Drift = 3f },
		new() { Level = 2.476f, Saw = 1f, Voices = 3, Detune = 10f, Spread = 0.5f, Cutoff = 1300f, EnvOct = 0.3f, EnvSec = 1.5f,
			Reso = 0.2f, Attack = 0.45f, Decay = 2f, Sustain = 0.85f, Release = 0.7f, Drift = 3f },
	};

	public static readonly PopTone[] Arp =
	{
		new() { Level = 1.157f, Saw = 1f, Voices = 5, Detune = 14f, Spread = 0.6f, Cutoff = 900f, EnvOct = 2.8f, EnvSec = 0.07f,
			Reso = 1.0f, Attack = 0.002f, Decay = 0.18f, Sustain = 0f, Release = 0.08f, Drift = 2f },
		new() { Level = 0.410f, Pulse = 1f, Width = 0.25f, Cutoff = 1400f, EnvOct = 2.2f, EnvSec = 0.06f,
			Reso = 0.6f, Attack = 0.002f, Decay = 0.22f, Sustain = 0f, Release = 0.08f, Drift = 2f },
	};

	/// <summary>The leads' glide and vibrato come from the note's expression, not the patch.</summary>
	public static readonly PopTone[] Lead =
	{
		new() { Level = 1.772f, Saw = 0.8f, Pulse = 0.5f, Width = 0.3f, Voices = 1, Detune = 7f, Cutoff = 1500f, EnvOct = 1.8f,
			EnvSec = 0.12f, Reso = 1.4f, Drive = 1.5f, Attack = 0.004f, Decay = 0.4f, Sustain = 0.7f,
			Release = 0.07f, VibHz = 5.5f, VibDelay = 0.25f, Drift = 2.5f },
		new() { Level = 1.373f, Pulse = 1f, Width = 0.5f, Sub = 0.2f, Cutoff = 1800f, EnvOct = 1.2f, EnvSec = 0.1f,
			Reso = 0.8f, Drive = 1.3f, Attack = 0.003f, Decay = 0.5f, Sustain = 0.8f,
			Release = 0.06f, VibHz = 5.5f, VibDelay = 0.25f, Drift = 2f },
	};
}
