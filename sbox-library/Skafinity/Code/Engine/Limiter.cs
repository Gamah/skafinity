using System;

namespace Skafinity;

/// <summary>
/// The master's loudness stage: a song is brought up to a loudness target and a lookahead peak
/// limiter holds it under a ceiling. Peak-normalising alone leaves a drum-led mix about 17 dB of
/// crest factor, so it plays well below everything else on the same device at the same volume.
/// </summary>
static class Limiter
{
	/// <summary>Seconds the gain is already down before a peak arrives, so nothing clips at the
	/// attack and the attack is a ramp rather than a step.</summary>
	const float LookaheadSeconds = 0.005f;
	/// <summary>Seconds the gain takes to come most of the way back after a peak. Long enough that
	/// it does not follow the waveform of a bass note (which is distortion), short enough that
	/// the bar after a hit is not ducked.</summary>
	const float ReleaseSeconds = 0.08f;
	/// <summary>Loudness blocks, in seconds, and the relative gate below the song's mean that drops
	/// silence and fades from the measure: the gating of ITU-R BS.1770, without its K-weighting.</summary>
	const float BlockSeconds = 0.4f;
	const float GateRelative = 0.1f;   // -10 dB

	/// <summary>Bring <paramref name="l"/>/<paramref name="r"/> to <paramref name="targetDb"/>
	/// (gated RMS, dBFS) with every sample at or under <paramref name="ceiling"/>.</summary>
	public static void Process( float[] l, float[] r, int sr, float targetDb, float ceiling )
	{
		int n = l.Length;
		if ( n == 0 ) return;
		float target = MathF.Pow( 10f, targetDb / 20f );
		float level = Loudness( l, r, sr );
		if ( level <= 1e-6f ) return;

		// The limiter takes level off the loud passages, so the gain that meets the target
		// before it falls short after; a second pass at the measured shortfall lands on it.
		var gain = new float[n];
		float g = target / level;
		Gains( l, r, sr, g, ceiling, gain );
		float got = LoudnessOf( l, r, sr, gain );
		if ( got > 1e-6f )
		{
			g *= Math.Clamp( target / got, 1f, 2f );
			Gains( l, r, sr, g, ceiling, gain );
		}
		for ( int i = 0; i < n; i++ )
		{
			l[i] *= gain[i];
			r[i] *= gain[i];
		}
	}

	static float Loudness( float[] l, float[] r, int sr ) => LoudnessOf( l, r, sr, null );

	// Gated RMS of the song with `gain` applied, or none.
	static float LoudnessOf( float[] l, float[] r, int sr, float[] gain )
	{
		int n = l.Length;
		int block = Math.Max( 1, (int)(BlockSeconds * sr) );
		int blocks = (n + block - 1) / block;
		var ms = new double[blocks];
		for ( int b = 0; b < blocks; b++ )
		{
			int from = b * block, to = Math.Min( n, from + block );
			double s = 0;
			for ( int i = from; i < to; i++ )
			{
				double k = gain == null ? 1.0 : gain[i];
				double a = l[i] * k, c = r[i] * k;
				s += a * a + c * c;
			}
			ms[b] = s / (2.0 * (to - from));
		}
		double mean = 0;
		for ( int b = 0; b < blocks; b++ ) mean += ms[b];
		mean /= blocks;
		double kept = 0;
		int count = 0;
		for ( int b = 0; b < blocks; b++ )
			if ( ms[b] >= mean * GateRelative ) { kept += ms[b]; count++; }
		return count == 0 ? 0f : (float)Math.Sqrt( kept / count );
	}

	// The gain each sample gets: makeup `g`, held so no sample of g·x passes the ceiling. The
	// sample's own need is ceiling/|g·x|; the minimum of that over a window centred on each sample
	// and then averaged over the same width can never exceed any one sample's need, and ramps over
	// the lookahead rather than stepping. The release is applied between the two.
	static void Gains( float[] l, float[] r, int sr, float g, float ceiling, float[] gain )
	{
		int n = l.Length;
		int h = Math.Max( 1, (int)(LookaheadSeconds * sr / 2) );
		for ( int i = 0; i < n; i++ )
		{
			float p = g * MathF.Max( MathF.Abs( l[i] ), MathF.Abs( r[i] ) );
			gain[i] = p > ceiling ? ceiling / p : 1f;
		}

		var held = new float[n];
		SlidingMin( gain, held, h );

		// Release: the gain may fall at once (the window already starts early) and rises at the
		// release rate, never above what the window allows.
		float rel = 1f - MathF.Exp( -1f / (ReleaseSeconds * sr) );
		float env = 1f;
		for ( int i = 0; i < n; i++ )
		{
			env = MathF.Min( held[i], env + rel * (1f - env) );
			held[i] = env;
		}

		// Box average over the same width: a ramp into each peak instead of a step. Past either end
		// the window repeats the end value, whose own window covers every sample that reaches it.
		int w = 2 * h + 1;
		float At( int k ) => held[k < 0 ? 0 : k >= n ? n - 1 : k];
		double sum = 0;
		for ( int k = -h - 1; k < h; k++ ) sum += At( k );
		for ( int i = 0; i < n; i++ )
		{
			sum += At( i + h ) - At( i - h - 1 );
			gain[i] = (float)(sum / w) * g;
		}
	}

	// out[i] = min of src over [i-h, i+h], with a monotonic queue.
	static void SlidingMin( float[] src, float[] dst, int h )
	{
		int n = src.Length;
		var q = new int[n];
		int head = 0, tail = 0;
		int next = 0;
		for ( int i = 0; i < n; i++ )
		{
			int hi = Math.Min( n - 1, i + h );
			for ( ; next <= hi; next++ )
			{
				while ( tail > head && src[q[tail - 1]] >= src[next] ) tail--;
				q[tail++] = next;
			}
			while ( q[head] < i - h ) head++;
			dst[i] = src[q[head]];
		}
	}
}
