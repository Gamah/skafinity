using System;

namespace Skafinity;

// The kit's DSP: a struck membrane as a bank of decaying modes, and the filter the kit's noise
// layers are shaped with. The voices that play them are in Drums/Kit.cs.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>
/// A STRUCK MEMBRANE IS ITS MODES. A drum head's partials sit at the zeros of the Bessel
/// functions, not at a harmonic series, and each one rings for its own time; a sine with an
/// envelope is a tone generator, and the inharmonic upper modes decaying faster than the
/// fundamental are what make it read as a skin. Each mode is a rotating phasor, two multiplies a
/// sample, so a seven-mode drum costs about what one <c>MathF.Sin</c> per sample did.
///
/// <para>All modes share one PITCH GLIDE, because the glide is tension: a hard stroke stretches
/// the head, every mode goes sharp together, and they settle together as the amplitude falls.
/// The rotation is recomputed every <see cref="Block"/> samples while the glide moves and never
/// once it has settled.</para>
/// </summary>
struct ModalBank
{
	const int Block = 16;

	readonly float[] _w, _amp, _dec, _re, _im, _cr, _ci;
	float _glide;
	int _tick;

	/// <param name="taus">Each mode's amplitude time constant, in seconds.</param>
	public ModalBank( float f0, float[] ratios, float[] gains, float[] taus, int sr )
	{
		int n = ratios.Length;
		_w = new float[n]; _amp = new float[n]; _dec = new float[n];
		_re = new float[n]; _im = new float[n]; _cr = new float[n]; _ci = new float[n];
		for ( int k = 0; k < n; k++ )
		{
			_w[k] = (float)(2 * Math.PI * f0 * ratios[k] / sr);
			_amp[k] = gains[k];
			_dec[k] = (float)Math.Exp( -1.0 / (sr * Math.Max( 1e-4, taus[k] )) );
			_re[k] = 1f;
		}
		_glide = -1f;
		_tick = 0;
	}

	/// <summary>The next sample. <paramref name="glide"/> multiplies every mode's frequency.
	/// </summary>
	public float Next( float glide )
	{
		if ( --_tick < 0 )
		{
			_tick = Block - 1;
			if ( glide != _glide )
			{
				_glide = glide;
				for ( int k = 0; k < _w.Length; k++ )
				{
					float w = _w[k] * glide;
					// A mode above Nyquist would fold back as a tone that is not in the drum.
					if ( w > 2.9f ) { _amp[k] = 0f; continue; }
					_cr[k] = MathF.Cos( w ); _ci[k] = MathF.Sin( w );
				}
			}
		}
		float s = 0f;
		for ( int k = 0; k < _w.Length; k++ )
		{
			float a = _amp[k];
			if ( a == 0f ) continue;
			float re = _re[k] * _cr[k] - _im[k] * _ci[k];
			float im = _re[k] * _ci[k] + _im[k] * _cr[k];
			_re[k] = re; _im[k] = im;
			s += im * a;
			a *= _dec[k];
			_amp[k] = a < 1e-6f ? 0f : a;
		}
		return s;
	}
}

/// <summary>The kit's soft clip: tanh's Padé form, exact to 2% and flat past ±3. The kit runs it
/// once a sample on every kick and snare, where MathF.Tanh is most of the voice's cost.</summary>
static class DrumClip
{
	public static float Tanh( float x )
	{
		if ( x >= 3f ) return 1f;
		if ( x <= -3f ) return -1f;
		float x2 = x * x;
		return x * (27f + x2) / (27f + 9f * x2);
	}
}

/// <summary>Two-pole state-variable filter in the trapezoidal form: unconditionally stable at
/// any corner, which the kit needs because its noise layers are shaped right up to 12 kHz at
/// whatever rate the song renders at — the Chamberlin form goes unstable there.</summary>
struct DrumSvf
{
	readonly float _a1, _a2, _a3, _k;
	float _ic1, _ic2;

	public DrumSvf( float fc, float q, int sr )
	{
		float g = MathF.Tan( MathF.PI * MathF.Min( fc, sr * 0.45f ) / sr );
		_k = 1f / MathF.Max( 0.05f, q );
		_a1 = 1f / (1f + g * (g + _k));
		_a2 = g * _a1;
		_a3 = g * _a2;
		_ic1 = 0f; _ic2 = 0f;
	}

	public float Low( float x ) { Tick( x, out float lp, out _ ); return lp; }

	public float High( float x )
	{
		Tick( x, out float lp, out float bp );
		return x - _k * bp - lp;
	}

	/// <summary>Band-pass with unity gain at the centre, whatever the Q.</summary>
	public float Band( float x ) { Tick( x, out _, out float bp ); return bp * _k; }

	void Tick( float x, out float lp, out float bp )
	{
		float v3 = x - _ic2;
		float v1 = _a1 * _ic1 + _a2 * v3;
		float v2 = _ic2 + _a2 * _ic1 + _a3 * v3;
		_ic1 = 2f * v1 - _ic1;
		_ic2 = 2f * v2 - _ic2;
		lp = v2; bp = v1;
	}
}

/// <summary>
/// The mode tables, as ratios to the drum's fundamental. MEASURED, from the close and mid mics of
/// Virtuosity Drums (Versilian Studios &amp; Karoryfer Samples, CC0-1.0,
/// github.com/sfzinstruments/virtuosity_drums): the strongest spectral peaks under 2 kHz of a
/// 16384-point FFT from 5 ms after the onset, on center hits at the top two velocity layers. The
/// recordings are not vendored and are not a dependency; these numbers are what lands.
/// </summary>
static class DrumModes
{
	/// <summary>The snare (snare_center): 229 Hz fundamental, the bottom head's 180 Hz under it,
	/// and the ring modes at 487/552 Hz nearly as loud as the fundamental — they are what a
	/// snare's "body" is. 2.13 is the ideal membrane's (1,1)-against-(2,1) ratio.</summary>
	public static readonly float[] SnareRatio = { 0.79f, 1f, 1.47f, 2.13f, 2.41f, 3.65f, 5.85f };
	public static readonly float[] SnareGain = { 0.55f, 1f, 0.50f, 0.80f, 0.85f, 0.45f, 0.35f };
	/// <summary>Ring time against the fundamental's. The upper modes are damped by the wires
	/// lying on the bottom head and by the stick, and go first.</summary>
	public static readonly float[] SnareTau = { 0.8f, 1f, 0.6f, 0.55f, 0.5f, 0.4f, 0.3f };

	/// <summary>A stick across the rim (snare_crossstick): a cluster of wood modes at 1139, 1270,
	/// 1763, 1811 and 1925 Hz, quoted against the strongest.</summary>
	public static readonly float[] StickRatio = { 0.65f, 0.72f, 1f, 1.03f, 1.09f };
	public static readonly float[] StickGain = { 0.9f, 0.6f, 1f, 0.7f, 0.65f };
	public static readonly float[] StickTau = { 1f, 0.9f, 0.8f, 0.75f, 0.7f };

	/// <summary>The toms (htom_center at 180 Hz, ltom_center at 116 Hz): the ideal membrane's
	/// 1.59 lands at 1.58 and 1.62, and the rest of the set is the (n,m) modes between 2 and
	/// 4.3 — inharmonic, which is the whole of why a tom is not a bass note.</summary>
	public static readonly float[] TomRatio = { 1f, 1.59f, 2.14f, 2.65f, 3.12f, 3.6f, 4.25f };
	public static readonly float[] TomGain = { 1f, 0.60f, 0.20f, 0.25f, 0.35f, 0.30f, 0.22f };
	public static readonly float[] TomTau = { 1f, 0.62f, 0.5f, 0.45f, 0.42f, 0.38f, 0.32f };

	/// <summary>The kick (kick_snoff on the kick mic): the head modes at 1.75 and 2.66 of the
	/// fundamental, 15 and 20 dB down and dying fast. Everything above them is the beater, not the
	/// drum; louder or longer, inharmonic modes make the kick ring hollow instead of thud.</summary>
	public static readonly float[] KickRatio = { 1f, 1.75f, 2.66f };
	public static readonly float[] KickGain = { 1f, 0.178f, 0.1f };
	public static readonly float[] KickTau = { 1f, 0.25f, 0.18f };

	/// <summary>Scale a table's ring times to seconds against a fundamental time constant.</summary>
	public static float[] Taus( float[] rel, float tau0 )
	{
		var t = new float[rel.Length];
		for ( int k = 0; k < rel.Length; k++ ) t[k] = rel[k] * tau0;
		return t;
	}

	/// <summary>A table's gains with the upper modes leaned up or down: each mode is multiplied
	/// by its ratio to the power of <paramref name="tilt"/>. A rimshot and a soft stroke are the
	/// same drum struck so that it speaks higher or lower in its own mode set.</summary>
	public static float[] Tilted( float[] gains, float[] ratios, float tilt )
	{
		var g = new float[gains.Length];
		for ( int k = 0; k < gains.Length; k++ ) g[k] = gains[k] * MathF.Pow( ratios[k], tilt );
		return g;
	}
}
