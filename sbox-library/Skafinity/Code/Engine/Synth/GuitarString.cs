using System;

namespace Skafinity;

// The plucked string of the rhythm guitar: an extended Karplus-Strong waveguide.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>
/// One plucked string as a single-loop waveguide: a delay line one period long, a fractional
/// all-pass that tunes it between samples, and a one-pole low-pass that is the string's loss,
/// so high harmonics die faster than the fundamental the way a real string's do.
///
/// Two positions along the string shape it, both as feed-forward combs over the loop's own
/// history. A pick at fraction β of the length cannot excite harmonics with a node there, and a
/// magnetic pickup at fraction β cannot hear them: <c>x[n] − x[n − βL]</c> for a loop of L
/// samples. The pick's comb shapes the excitation, the pickup's shapes the output, and the
/// pickup's own inductance-and-cable resonance is a resonant low-pass after it.
///
/// Every frequency is in Hz, so a rig sounds the same at every render rate (the harness renders
/// at 8–22 kHz, the players at 44.1 kHz).
/// </summary>
struct GuitarString
{
	readonly float[] _line;
	readonly int _n;            // whole-sample part of the loop delay
	readonly int _pickup;       // pickup comb delay, samples
	readonly float _apA;        // fractional all-pass coefficient
	readonly float _lpA;        // loop low-pass pole
	readonly float _gain;       // loop gain per period
	float _apX1, _apY1, _lp;
	int _w;
	readonly float[] _exc;      // the pluck, fed into the loop over its first period
	BiquadF _pickupRes;

	/// <param name="t60">Seconds for the fundamental to fall 60 dB.</param>
	/// <param name="dampHz">The loop low-pass corner: how fast the upper harmonics die relative
	/// to the fundamental. Low is a palm on the strings, high is an open string.</param>
	/// <param name="pickHz">The pluck's brightness: how sharp the pick's edge leaves the pulse's
	/// corners. A hard pick is bright, a soft or muted one dull.</param>
	public GuitarString( float freq, int sr, float t60, float dampHz, float pickPos,
		float pickupPos, float pickHz, float pickupHz, float pickupQ, uint seed )
	{
		float loop = sr / Math.Max( 20f, freq );
		_lpA = MathF.Exp( -2f * MathF.PI * dampHz / sr );
		// The low-pass delays the loop as well as damping it; its phase delay at the fundamental
		// comes off the line so the string stays in tune.
		float w0 = 2f * MathF.PI * freq / sr;
		float lpDelay = MathF.Atan2( _lpA * MathF.Sin( w0 ), 1f - _lpA * MathF.Cos( w0 ) ) / w0;
		float rest = Math.Max( 2.2f, loop - lpDelay );
		_n = (int)(rest - 0.2f);
		float d = rest - _n;                     // 0.2..1.2: the all-pass's well-behaved range
		_apA = (1f - d) / (1f + d);
		_line = new float[_n];
		_gain = LoopGain( t60, freq );
		_apX1 = _apY1 = _lp = 0f;
		_w = 0;
		_pickup = Math.Clamp( (int)(pickupPos * loop + 0.5f), 1, _n - 1 );
		_pickupRes = BiquadF.LowPass( pickupHz, pickupQ, sr );

		// The pluck. A string released from a pick at fraction β moves as a rectangular velocity
		// pulse βL long, whose harmonics fall as sin(πkβ)/k: the pick-position comb and the
		// pluck's natural roll-off in one shape. The pick's edge rounds its corners (a one-pole at
		// pickHz, run over the period twice so it wraps), a little noise is the scrape, and the
		// mean comes off so no DC circulates. Scaled to a fixed RMS, so a pick's brightness does
		// not also change its level.
		_exc = new float[_n];
		int pick = Math.Clamp( (int)(pickPos * loop + 0.5f), 1, _n - 1 );
		uint s = seed | 1u;
		for ( int i = 0; i < _n; i++ )
		{
			s ^= s << 13; s ^= s >> 17; s ^= s << 5;
			_exc[i] = (i < pick ? 1f : 0f) + PickScrape * ((s & 0xFFFFFF) / 8388608f - 1f);
		}
		float a = MathF.Exp( -2f * MathF.PI * pickHz / sr ), y = 0f;
		for ( int pass = 0; pass < 2; pass++ )
			for ( int i = 0; i < _n; i++ ) { y = (1f - a) * _exc[i] + a * y; if ( pass == 1 ) _exc[i] = y; }
		double sum = 0, sq = 0;
		for ( int i = 0; i < _n; i++ ) sum += _exc[i];
		float mean = (float)(sum / _n);
		for ( int i = 0; i < _n; i++ ) { _exc[i] -= mean; sq += _exc[i] * _exc[i]; }
		float norm = (float)(0.5 / Math.Sqrt( Math.Max( 1e-12, sq / _n ) ));
		for ( int i = 0; i < _n; i++ ) _exc[i] *= norm;
	}

	/// <summary>The pick's scrape against the winding, relative to the pluck itself.</summary>
	const float PickScrape = 0.15f;

	static float LoopGain( float t60, float freq ) =>
		MathF.Pow( 10f, -3f / (Math.Max( 0.01f, t60 ) * Math.Max( 20f, freq )) );

	/// <summary>The next sample, as the pickup hears it.</summary>
	/// <param name="i">Samples since the pluck; the excitation feeds in over the first period.</param>
	public float Next( int i )
	{
		float v = _line[_w];
		float ap = _apA * v + _apX1 - _apA * _apY1;
		_apX1 = v; _apY1 = ap;
		_lp = (1f - _lpA) * ap + _lpA * _lp;
		float s = _gain * _lp + (i < _n ? _exc[i] : 0f);
		_line[_w] = s;
		int back = _w - _pickup; if ( back < 0 ) back += _n;
		float outp = s - _line[back];
		if ( ++_w == _n ) _w = 0;
		return _pickupRes.Next( outp );
	}
}

/// <summary>A direct-form-I biquad in float, with the RBJ cookbook designs. Every corner is clamped
/// under Nyquist, so a rig written for 44.1 kHz stays stable at the harness's 8 kHz.</summary>
struct BiquadF
{
	float _b0, _b1, _b2, _a1, _a2;
	float _x1, _x2, _y1, _y2;

	public float Next( float x )
	{
		float y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
		_x2 = _x1; _x1 = x; _y2 = _y1; _y1 = y;
		return y;
	}

	static BiquadF Make( double b0, double b1, double b2, double a0, double a1, double a2 ) => new()
	{
		_b0 = (float)(b0 / a0), _b1 = (float)(b1 / a0), _b2 = (float)(b2 / a0),
		_a1 = (float)(a1 / a0), _a2 = (float)(a2 / a0),
	};

	static (double cs, double alpha) W( float hz, float q, int sr )
	{
		double w = 2 * Math.PI * Math.Min( hz, sr * 0.45f ) / sr;
		return (Math.Cos( w ), Math.Sin( w ) / (2 * Math.Max( 0.05f, q )));
	}

	public static BiquadF LowPass( float hz, float q, int sr )
	{
		var (c, al) = W( hz, q, sr );
		return Make( (1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al );
	}

	public static BiquadF HighPass( float hz, float q, int sr )
	{
		var (c, al) = W( hz, q, sr );
		return Make( (1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al );
	}

	public static BiquadF Peak( float hz, float q, float db, int sr )
	{
		var (c, al) = W( hz, q, sr );
		double A = Math.Pow( 10, db / 40 );
		return Make( 1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A );
	}

	/// <summary>Shelf with slope 1. <paramref name="high"/> picks the end that moves.</summary>
	public static BiquadF Shelf( float hz, float db, bool high, int sr )
	{
		double A = Math.Pow( 10, db / 40 );
		double w = 2 * Math.PI * Math.Min( hz, sr * 0.45f ) / sr, c = Math.Cos( w );
		double al = Math.Sin( w ) / 2 * Math.Sqrt( 2 ), k = 2 * Math.Sqrt( A ) * al;
		return high
			? Make( A * ((A + 1) + (A - 1) * c + k ), -2 * A * ((A - 1) + (A + 1) * c),
				A * ((A + 1) + (A - 1) * c - k), (A + 1) - (A - 1) * c + k,
				2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - k )
			: Make( A * ((A + 1) - (A - 1) * c + k ), 2 * A * ((A - 1) - (A + 1) * c),
				A * ((A + 1) - (A - 1) * c - k), (A + 1) + (A - 1) * c + k,
				-2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - k );
	}
}
