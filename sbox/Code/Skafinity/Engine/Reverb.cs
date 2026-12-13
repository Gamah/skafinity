using System;

namespace Skafinity;

/// <summary>What one song's room is: drawn per song, so no two rooms are quite alike.</summary>
struct Room
{
	public float Rt60;      // seconds for the tail to fall 60 dB at low frequencies
	public float Bright;    // Hz, where the tail's high end starts dying faster than its body
	public float PreDelay;  // seconds between a note and its first reflection
	public float Size;      // scales every delay line: a bigger room spaces its echoes wider
}

/// <summary>
/// The room: a feedback delay network. The send is high-passed (low end in a room is mud, and the
/// bass and kick never send), pre-delayed, diffused through four allpasses, then circulated
/// through eight delay lines mixed by a Householder matrix. Each line's gain gives the room its
/// RT60, and a low-pass in each loop makes the top decay faster than the body, as air and walls
/// do. The lines' lengths are mutually prime and slowly modulated, so the tail is dense rather
/// than a set of pitched combs. Even lines feed the left output and odd the right, which is what
/// makes it a stereo room rather than one mono tail in both ears.
/// </summary>
static class Reverb
{
	/// <summary>Delay lines at Size 1, milliseconds.</summary>
	static readonly float[] LineMs = { 29.7f, 37.1f, 41.1f, 43.7f, 47.9f, 53.3f, 59.1f, 67.3f };
	static readonly float[] DiffuseMs = { 4.7f, 3.6f, 12.7f, 9.3f };
	const float DiffuseGain = 0.6f;
	const float SendHighpass = 250f;
	const float ModDepthMs = 0.25f;

	/// <summary>Add the room's response to <paramref name="send"/> onto L and R, scaled by
	/// <paramref name="gain"/>, reporting the fraction done to <paramref name="progress"/>.</summary>
	public static void Process( float[] send, float[] L, float[] R, in Room room, float gain, int sr,
		Action<double> progress = null )
	{
		int n = Math.Min( send.Length, L.Length );
		const int N = 8;
		var lines = new float[N][];
		var len = new float[N];
		var w = new int[N];
		var g = new float[N];
		var lp = new float[N];
		// Each line's modulation as a rotating phasor: sin and cos advanced by one rotation per
		// sample, the same sine Math.Sin would give, without a Sin per line per sample.
		var modS = new double[N];
		var modC = new double[N];
		var rotS = new double[N];
		var rotC = new double[N];
		int mod = 2 * (int)(ModDepthMs * 0.001f * sr) + 4;
		for ( int k = 0; k < N; k++ )
		{
			len[k] = LineMs[k] * room.Size * 0.001f * sr;
			lines[k] = new float[(int)len[k] + mod + 2];
			g[k] = MathF.Pow( 10f, -3f * len[k] / (Math.Max( 0.1f, room.Rt60 ) * sr) );
			double wk = 2 * Math.PI * (0.31 + 0.13 * k) / sr;
			modC[k] = 1; rotS[k] = Math.Sin( wk ); rotC[k] = Math.Cos( wk );
		}
		float dampA = 1f - MathF.Exp( -2f * MathF.PI * room.Bright / sr );
		float hpA = MathF.Exp( -2f * MathF.PI * SendHighpass / sr );

		var dif = new float[DiffuseMs.Length][];
		var di = new int[DiffuseMs.Length];
		for ( int k = 0; k < dif.Length; k++ ) dif[k] = new float[Math.Max( 1, (int)(DiffuseMs[k] * 0.001f * sr) )];

		int pre = Math.Max( 1, (int)(room.PreDelay * sr) );
		var preBuf = new float[pre];
		int pi = 0;
		float hpX = 0f, hpY = 0f;
		var outv = new float[N];
		float depth = ModDepthMs * 0.001f * sr;
		float norm = gain / MathF.Sqrt( N );

		for ( int i = 0; i < n; i++ )
		{
			if ( progress != null && (i & 0xFFFF) == 0 ) progress( i / (double)n );
			// The send, high-passed and pre-delayed.
			float x = send[i];
			hpY = hpA * (hpY + x - hpX); hpX = x;
			float s = preBuf[pi]; preBuf[pi] = hpY; if ( ++pi >= pre ) pi = 0;

			// Schroeder allpasses: the attack of the room smeared into a wash before it circulates.
			for ( int k = 0; k < dif.Length; k++ )
			{
				var b = dif[k];
				float d = b[di[k]];
				float v = s + DiffuseGain * d;
				b[di[k]] = v;
				s = d - DiffuseGain * v;
				if ( ++di[k] >= b.Length ) di[k] = 0;
			}

			// Read each line at its modulated length, damp it, and mix through the Householder
			// matrix (reflect about the mean), which keeps the loop lossless before the gains.
			float sum = 0f;
			for ( int k = 0; k < N; k++ )
			{
				var b = lines[k];
				double rd = w[k] - len[k] - depth * (1 + modS[k]);
				double ms = modS[k];
				modS[k] = ms * rotC[k] + modC[k] * rotS[k];
				modC[k] = modC[k] * rotC[k] - ms * rotS[k];
				while ( rd < 0 ) rd += b.Length;
				int r0 = (int)rd; float fr = (float)(rd - r0);
				int r1 = r0 + 1 >= b.Length ? 0 : r0 + 1;
				float v = b[r0] + (b[r1] - b[r0]) * fr;
				lp[k] += dampA * (v - lp[k]);
				outv[k] = lp[k] * g[k];
				sum += outv[k];
			}
			float mean = sum * (2f / N);
			float l = 0f, r = 0f;
			for ( int k = 0; k < N; k++ )
			{
				var b = lines[k];
				b[w[k]] = outv[k] - mean + ((k & 1) == 0 ? s : -s);
				if ( ++w[k] >= b.Length ) w[k] = 0;
				if ( (k & 1) == 0 ) l += (k & 2) == 0 ? outv[k] : -outv[k];
				else r += (k & 2) == 0 ? outv[k] : -outv[k];
			}
			L[i] += l * norm;
			R[i] += r * norm;
		}
		progress?.Invoke( 1 );
	}
}
