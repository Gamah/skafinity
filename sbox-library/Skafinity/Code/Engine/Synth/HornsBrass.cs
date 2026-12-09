using System;

namespace Skafinity;

// The horn section's instruments: trumpet, saxophone and trombone as a lip- or reed-driven
// additive voice.
//
// Part of the MusicGen engine — see MusicGen.cs.

enum HornKind { Trumpet, Sax, Trombone }

/// <summary>One horn note: everything <see cref="HornSynth.Render"/> reads. The pitch-gesture
/// fields mean what they mean on <see cref="Patch"/>.</summary>
struct HornNote
{
	public int Start, Dur;
	public float Freq, Amp, Pan;
	public HornKind Kind;
	/// <summary>How hard the note is blown, 0..1. Sets the note's peak brightness, not its level:
	/// <see cref="Amp"/> is the level.</summary>
	public float Dyn;
	/// <summary>Scales every corner frequency: the TONE knob and the per-take variation.</summary>
	public float Bright;
	public double Decay;     // sec, exp time constant of the fall from the attack peak
	public float PhaseSeed;  // 0..1, decorrelates the double-tracked takes
	public float Vibrato, VibDepth, BendSemis, BendTime, ScoopSemis;
	public float BendUpSemis, BendUpStart, BendUpTime, BendUpHold;
}

/// <summary>
/// A brass or reed note is a harmonic series whose SHAPE follows how hard the player blows. At
/// the lips (or reed) a louder pressure wave steepens, so the upper harmonics grow faster than
/// the fundamental: a brass note gets brighter as it gets louder, through its own attack, its
/// decay and across dynamics. The voice is the series with each harmonic's gain a function of
/// the instantaneous blowing level <c>e</c>: the instrument's loud spectrum, tilted down above a
/// corner by <c>(f / corner)^(Tilt · ln e)</c>, i.e. Tilt × 6 dB/octave per neper below full
/// blowing. Fitted against the VSCO 2 CE trumpet and tenor trombone staccato samples (CC0),
/// soft against loud at one pitch.
///
/// On top of the series: the lip locking on (the note starts flat and settles), the breath
/// that precedes the buzz, and a little steady breath. Pure function of the note: no shared
/// state, so any window of the buffer can be rendered independently.
/// </summary>
static class HornSynth
{
	struct Tone
	{
		public float Attack;     // sec, the sin² rise of the blowing level
		public float Corner;     // Hz where the loud spectrum starts to roll off
		public float Slope;      // its roll-off, × 6 dB/octave
		public float LowCut;     // Hz, the bore's first-order cut under the fundamental
		public float Formant;    // the bell's resonance: peak gain (×) above the series…
		public float FormantHz;  // …centred here…
		public float FormantOct; // …this many octaves wide (one standard deviation)
		public float DynCorner;  // Hz above which softer blowing darkens
		public float Tilt;       // the darkening, × 6 dB/octave per neper of level
		public float Floor;      // the level the fall from the attack peak settles at: above the
		                         // staccato fit's, since a section holding a stab keeps its air up
		public float LockSemis;  // how flat the note starts while the lips lock on
		public float LockTime;   // sec to settle
		public float Chiff;      // breath before the buzz, relative to the note
		public float Breath;     // steady breath
		public float NoiseHz;    // centre of the breath band
		public float Gain;       // level trim, so the three sit level in a chord
	}

	// Attack: the reference staccatos rise 10–90 % in 40–55 ms and peak at 65–75 ms; a sin² rise
	// spends 0.6 of its length between 10 and 90 %. Loud spectra: the trumpet's weak fundamental
	// under a ~1.2 kHz peak, falling ~18 dB/oct above 1.5 kHz; the trombone's flat to ~1.3 kHz
	// and falling only ~7 dB/oct, the brassiest of the three when loud. Tilt: the trombone 15 dB
	// softer loses ~7.5 dB/oct above 300 Hz, the trumpet 9 dB softer ~6 dB/oct above 900 Hz. The
	// saxophone (no reference) is a conical reed: a full low end, less dynamic darkening, more
	// breath.
	static readonly Tone[] Tones =
	{
		new Tone // trumpet
		{
			Attack = 0.075f, Corner = 1600f, Slope = 2.5f, LowCut = 550f,
			Formant = 1.8f, FormantHz = 1300f, FormantOct = 0.5f,
			DynCorner = 900f, Tilt = 1.0f, Floor = 0.65f,
			LockSemis = -0.2f, LockTime = 0.030f,
			Chiff = 0.10f, Breath = 0.006f, NoiseHz = 2600f, Gain = 1.00f,
		},
		new Tone // saxophone
		{
			Attack = 0.055f, Corner = 1300f, Slope = 2.2f, LowCut = 220f,
			Formant = 0.8f, FormantHz = 900f, FormantOct = 0.6f,
			DynCorner = 450f, Tilt = 0.55f, Floor = 0.65f,
			LockSemis = -0.09f, LockTime = 0.018f,
			Chiff = 0.12f, Breath = 0.022f, NoiseHz = 1900f, Gain = 1.00f,
		},
		new Tone // trombone
		{
			Attack = 0.085f, Corner = 1300f, Slope = 1.2f, LowCut = 150f,
			Formant = 0.4f, FormantHz = 600f, FormantOct = 0.7f,
			DynCorner = 300f, Tilt = 0.72f, Floor = 0.65f,
			LockSemis = -0.24f, LockTime = 0.035f,
			Chiff = 0.08f, Breath = 0.006f, NoiseHz = 1300f, Gain = 1.00f,
		},
	};

	const int MaxHarm = 40;
	const int Block = 32;            // samples between spectrum updates; e moves slowly
	const float Release = 0.030f;    // sec, the tongue stopping the note
	const float ShortAttack = 0.4f;  // the longest share of a short note its attack may take

	/// <summary>Add one note into <paramref name="L"/>/<paramref name="R"/>, writing only
	/// samples in <c>[clipFrom, clipTo)</c>.</summary>
	public static void Render( in HornNote n, float[] L, float[] R, int clipFrom, int clipTo, int sr )
	{
		if ( n.Amp <= 0f || n.Dur <= 0 || n.Freq <= 0f ) return;
		var t = Tones[(int)n.Kind];
		int end = Math.Min( Math.Min( L.Length, n.Start + n.Dur ), clipTo );
		if ( end <= Math.Max( n.Start, clipFrom ) ) return;
		Osc.StereoGains( n.Pan, out float gL, out float gR );

		int dur = n.Dur;
		// Two players never tongue alike: the take's seed moves its attack and lip lock by ±20 %.
		float player = 0.8f + 0.4f * n.PhaseSeed;
		int atk = Math.Max( 1, (int)(Math.Min( t.Attack * player, ShortAttack * dur / sr ) * sr) );
		int rel = Math.Max( 1, Math.Min( (int)(Release * sr), dur / 3 ) );
		double decSamp = Math.Max( 1.0, n.Decay * sr );
		float dyn = Math.Clamp( n.Dyn, 0.05f, 1f );

		// The series, bounded so the sharpest gesture keeps the top harmonic under Nyquist.
		float bright = Math.Max( 0.05f, n.Bright );
		int H = Math.Min( MaxHarm, (int)(0.45f * sr / (n.Freq * 1.15f)) );
		if ( H < 1 ) return;
		var wff = new float[H];   // the loud spectrum
		var lnr = new float[H];   // ln( f / DynCorner ), ≥ 0
		var g0 = new float[H];
		var g1 = new float[H];
		float corner = t.Corner * bright, dynCorner = t.DynCorner * bright;
		double norm = 0;
		for ( int h = 0; h < H; h++ )
		{
			float f = n.Freq * (h + 1);
			float lo = f / t.LowCut;
			float oc = MathF.Log2( f / (t.FormantHz * bright) ) / t.FormantOct;
			float w = lo / MathF.Sqrt( 1f + lo * lo ) / (1f + MathF.Pow( f / corner, t.Slope ))
				* (1f + t.Formant * MathF.Exp( -0.5f * oc * oc ));
			wff[h] = w;
			lnr[h] = MathF.Max( 0f, MathF.Log( f / dynCorner ) );
			norm += w * w;
		}
		// Unit rms at full blowing, so Amp is the level whatever the pitch and the instrument.
		float scale = n.Amp * t.Gain / (float)Math.Sqrt( norm * 0.5 );

		// The blowing level at sample i: a sin² rise, a fall towards Floor, the tongue's stop.
		float Level( int i )
		{
			float e;
			if ( i < atk ) { float s = MathF.Sin( 0.5f * MathF.PI * i / atk ); e = s * s; }
			else e = t.Floor + (1f - t.Floor) * (float)Math.Exp( -(i - atk) / decSamp );
			if ( i >= dur - rel ) e *= MathF.Max( 0f, (dur - i) / (float)rel );
			return e;
		}

		// Harmonic gains at blowing level e: the loud spectrum, darkened by how far below this
		// note's dynamic and full blowing the level sits.
		void Gains( float e, float[] g )
		{
			float lb = MathF.Log( MathF.Max( 1e-4f, e * dyn ) ) * t.Tilt;
			for ( int h = 0; h < H; h++ ) g[h] = wff[h] * MathF.Exp( lb * lnr[h] );
		}

		// Breath: hashed white noise through a band-pass (Chamberlin SVF), seeded by the note.
		uint rs = unchecked( (uint)n.Start * 2654435761u ^ (uint)(n.Freq * 977f) ^ 0x5BD1E995u );
		float nf = 2f * MathF.Sin( MathF.PI * MathF.Min( t.NoiseHz * bright, sr * 0.16f ) / sr );
		float nLow = 0f, nBand = 0f;

		var pm = new PitchShape( n, t, sr, dur );
		double phase = n.PhaseSeed;
		double inc = n.Freq / (double)sr;

		// Every sample from the note's start advances the oscillator and the breath filter, so a
		// window that starts mid-note lands on the same state; the series runs only inside it.
		float e1 = Level( 0 );
		Gains( e1, g1 );
		for ( int b0 = 0; n.Start + b0 < end; b0 += Block )
		{
			int b1 = Math.Min( b0 + Block, dur );
			float e0 = e1;
			e1 = Level( b1 );
			var gt = g0; g0 = g1; g1 = gt;
			Gains( e1, g1 );
			bool live = n.Start + b1 > clipFrom;
			float invLen = 1f / (b1 - b0);
			for ( int i = b0; i < b1 && n.Start + i < end; i++ )
			{
				phase += inc * pm.At( i );
				rs = unchecked( rs * 1664525u + 1013904223u );
				float wn = rs / 2147483648f - 1f;
				float hp = wn - nLow - 1.2f * nBand; nBand += nf * hp; nLow += nf * nBand;
				int idx = n.Start + i;
				if ( !live || idx < clipFrom ) continue;

				float u = (i - b0) * invLen;
				float e = e0 + (e1 - e0) * u;
				phase -= Math.Floor( phase );
				float ph = (float)(phase * (2 * Math.PI));
				float c2 = 2f * MathF.Cos( ph );
				float sPrev = 0f, sCur = MathF.Sin( ph ), acc = 0f;
				for ( int h = 0; h < H; h++ )
				{
					acc += (g0[h] + (g1[h] - g0[h]) * u) * sCur;
					float sNext = c2 * sCur - sPrev;
					sPrev = sCur; sCur = sNext;
				}
				float chiff = i < atk ? t.Chiff * (1f - i / (float)atk) : 0f;
				float val = (acc * e + nBand * (chiff + t.Breath * e)) * scale;
				L[idx] += val * gL;
				R[idx] += val * gR;
			}
		}
	}

	// Pitch multiplier along a note: the lips locking on, then the shared pitch gestures (same
	// shapes as RenderEvent's), then vibrato.
	readonly struct PitchShape
	{
		readonly HornNote _n;
		readonly float _lockSemis;
		readonly int _sr, _dur, _lock, _vibDelay, _vibRamp, _scoopWin, _bendT, _up0, _upRise, _upR0;

		public PitchShape( in HornNote n, in Tone t, int sr, int dur )
		{
			_n = n; _sr = sr; _dur = dur; _lockSemis = t.LockSemis * (1.2f - 0.4f * n.PhaseSeed);
			_lock = Math.Max( 1, (int)(t.LockTime * sr) );
			_vibDelay = (int)(0.18f * sr);
			_vibRamp = Math.Max( 1, (int)(0.16f * sr) );
			_scoopWin = Math.Max( 1, Math.Min( dur, (int)(0.16f * sr) ) );
			_bendT = Math.Min( dur, Math.Max( 1, (int)(n.BendTime * sr) ) );
			_up0 = (int)(n.BendUpStart * sr);
			_upRise = Math.Max( 1, (int)(n.BendUpTime * sr) );
			_upR0 = n.BendUpHold > 0f ? _up0 + _upRise + (int)(n.BendUpHold * sr) : int.MaxValue;
		}

		public float At( int i )
		{
			float semis = 0f;
			if ( i < _lock ) { float u = 1f - i / (float)_lock; semis += _lockSemis * u * u; }
			if ( _n.BendSemis != 0f && _n.BendTime > 0f && i < _bendT )
			{
				float u = i / (float)_bendT;
				semis += _n.BendSemis * (1f - u * u * (3f - 2f * u));
			}
			if ( _n.ScoopSemis != 0f && i < _scoopWin )
				semis += _n.ScoopSemis * MathF.Sin( i / (float)_scoopWin * MathF.PI );
			if ( _n.BendUpSemis != 0f && _n.BendUpTime > 0f && i >= _up0 )
			{
				float u = Math.Min( 1f, (i - _up0) / (float)_upRise );
				float amt = u * u * (3f - 2f * u);
				if ( i >= _upR0 ) { float w = Math.Min( 1f, (i - _upR0) / (float)_upRise ); amt = 1f - w * w * (3f - 2f * w); }
				semis += _n.BendUpSemis * amt;
			}
			float mul = semis != 0f ? MathF.Pow( 2f, semis / 12f ) : 1f;
			if ( _n.Vibrato > 0f && _n.VibDepth > 0f && i > _vibDelay )
			{
				float ramp = MathF.Min( 1f, (i - _vibDelay) / (float)_vibRamp );
				mul *= 1f + _n.VibDepth * ramp * MathF.Sin( i / (float)_sr * _n.Vibrato * 2f * MathF.PI );
			}
			return mul;
		}
	}
}
