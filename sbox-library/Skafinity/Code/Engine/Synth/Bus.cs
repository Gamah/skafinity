namespace Skafinity;

// Where the voices write: the stereo mix, and the reverb send.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>The song's stereo mix and its mono reverb send, as one voice writes to them: each
/// voice's bus carries its own send level, so the one room hears each instrument at its own
/// amount.</summary>
readonly struct Bus
{
	public readonly float[] L, R, S;
	public readonly float Send;

	public Bus( float[] l, float[] r, float[] s, float send ) { L = l; R = r; S = s; Send = send; }

	public int Length => L.Length;

	public void Add( int i, float l, float r )
	{
		L[i] += l;
		R[i] += r;
		if ( Send > 0f ) S[i] += (l + r) * 0.5f * Send;
	}
}
