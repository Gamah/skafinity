using System;

using static Skafinity.Osc;

namespace Skafinity;

// The lead line's instrument models, and the one note format they all render from.
//
// Part of the MusicGen engine — see MusicGen.cs.

/// <summary>Which instrument model sounds a lead note.</summary>
enum LeadModel { Trumpet, Sax, Trombone, Organ, Guitar }

/// <summary>Everything one lead note needs. <see cref="LeadSynth.Render"/> is a pure function of
/// this struct, so a note can be rendered whole or window by window, on any thread.</summary>
struct LeadNote
{
	public LeadModel Model;
	public int Start, Dur;       // samples; Dur is the held length, the model's release rings past it
	public float Freq, Amp, Pan;
	public double DecaySec;      // the accent's fall toward the sustain level (winds)
	public float Tone;           // the TONE knob as a multiple of its default: 1 = the model as measured
	public float Drive;          // guitar: the DISTORTION knob's value
	public int Genre;            // guitar: which amp the genre plugs into (see LeadString.Amps)
	public float VibRate;        // Hz; 0 = no vibrato
	public Voicing Vc;           // the expression gestures (Expression.cs), in their own units
}

static class LeadSynth
{
	/// <summary>Samples the note sounds for past <see cref="LeadNote.Dur"/>, per model.</summary>
	public static int Tail( in LeadNote n, int sr ) => n.Model switch
	{
		LeadModel.Guitar => (int)(LeadString.ReleaseSec * 7 * sr),
		LeadModel.Organ => (int)(LeadOrgan.ReleaseSec * 7 * sr),
		_ => (int)(LeadWind.Tones[(int)n.Model].Release * 7 * sr),
	};

	/// <summary>Add the note into <paramref name="L"/>/<paramref name="R"/>, writing only indices
	/// in <c>[clipFrom, clipTo)</c>. The note is always computed from its own start, because every
	/// model carries state (a string, a filter) that cannot be resumed mid-note.</summary>
	public static void Render( in LeadNote n, float[] L, float[] R, int clipFrom, int clipTo, int sr )
	{
		int end = Math.Min( Math.Min( L.Length, clipTo ), n.Start + n.Dur + Tail( n, sr ) );
		if ( n.Amp <= 0f || end <= Math.Max( clipFrom, n.Start ) ) return;
		StereoGains( n.Pan, out float gL, out float gR );
		var o = new Out { L = L, R = R, From = clipFrom, Start = n.Start, End = end, GL = gL * n.Amp, GR = gR * n.Amp };
		switch ( n.Model )
		{
			case LeadModel.Guitar: LeadString.Render( n, ref o, sr ); break;
			case LeadModel.Organ: LeadOrgan.Render( n, ref o, sr ); break;
			default: LeadWind.Render( n, ref o, sr ); break;
		}
	}

	/// <summary>Where a model writes: the note's span in the buffer and the window it owns.</summary>
	public struct Out
	{
		public float[] L, R;
		public int From, Start, End;
		public float GL, GR;
		/// <summary>Samples from the note's start the model must compute.</summary>
		public int Length => End - Start;
		public void Add( int i, float v )
		{
			int idx = Start + i;
			if ( idx < From ) return;
			L[idx] += v * GL;
			R[idx] += v * GR;
		}
	}

	/// <summary>The expression gestures as a pitch multiplier at sample <paramref name="i"/> of the
	/// note: delayed vibrato, the bend-in, the scoop, and the bend-up. The same gestures, in the
	/// same units, as the subtractive voices take them (Synth/Render.cs), so a voicing rolled for
	/// the lead means the same thing whichever model plays it.</summary>
	public static double PitchMul( in LeadNote n, int i, int sr )
	{
		var v = n.Vc;
		double vib = 1.0;
		if ( n.VibRate > 0f && v.VibDepth > 0f )
		{
			double ramp = Math.Clamp( (i - 0.18 * sr) / (0.16 * sr), 0.0, 1.0 );
			if ( ramp > 0 ) vib = 1.0 + v.VibDepth * ramp * Math.Sin( i / (double)sr * n.VibRate * 2 * Math.PI );
		}
		double semis = 0;
		if ( v.BendSemis != 0f && v.BendTime > 0f )
		{
			int bt = Math.Min( n.Dur, Math.Max( 1, (int)(v.BendTime * sr) ) );
			if ( i < bt ) { double u = i / (double)bt; semis += v.BendSemis * (1 - u * u * (3 - 2 * u)); }
		}
		int scoop = Math.Max( 1, (int)(0.16 * sr) );
		if ( v.ScoopSemis != 0f && i < scoop )
			semis += v.ScoopSemis * Math.Sin( i / (double)Math.Min( n.Dur, scoop ) * Math.PI );
		if ( v.BendUpSemis != 0f && v.BendUpTime > 0f )
		{
			int b0 = (int)(v.BendUpStart * sr);
			int rise = Math.Max( 1, (int)(v.BendUpTime * sr) );
			if ( i >= b0 )
			{
				double u = Math.Min( 1.0, (i - b0) / (double)rise );
				double amt = u * u * (3 - 2 * u);
				if ( v.BendUpHold > 0f )
				{
					int r0 = b0 + rise + (int)(v.BendUpHold * sr);
					if ( i >= r0 ) { double w = Math.Min( 1.0, (i - r0) / (double)rise ); amt = 1 - w * w * (3 - 2 * w); }
				}
				semis += v.BendUpSemis * amt;
			}
		}
		return semis != 0 ? vib * Math.Pow( 2.0, semis / 12.0 ) : vib;
	}

	/// <summary>The lowest pitch multiplier the gestures can reach, for sizing a delay line.</summary>
	public static double MinPitchMul( in LeadNote n )
	{
		double s = Math.Min( 0f, n.Vc.BendSemis ) + Math.Min( 0f, n.Vc.ScoopSemis ) + Math.Min( 0f, n.Vc.BendUpSemis );
		return Math.Pow( 2.0, s / 12.0 ) * (1.0 - Math.Abs( n.Vc.VibDepth ));
	}

	/// <summary>Deterministic noise in [-1, 1): an LCG step. Seeded per note, never shared.</summary>
	public static float Noise( ref uint s )
	{
		s = unchecked( s * 1664525u + 1013904223u );
		return s / 2147483648f - 1f;
	}

	public static uint Seed( in LeadNote n ) =>
		unchecked( (uint)n.Start * 2654435761u ^ (uint)(n.Freq * 40503f) ^ 0x9E3779B9u );
}

/// <summary>An RBJ biquad (direct form I), for the models' fixed filters.</summary>
struct LeadBiquad
{
	float b0, b1, b2, a1, a2, x1, x2, y1, y2;

	public float Run( float x )
	{
		float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
		x2 = x1; x1 = x; y2 = y1; y1 = y;
		return y;
	}

	static LeadBiquad Make( double b0, double b1, double b2, double a0, double a1, double a2 ) => new LeadBiquad
	{
		b0 = (float)(b0 / a0), b1 = (float)(b1 / a0), b2 = (float)(b2 / a0),
		a1 = (float)(a1 / a0), a2 = (float)(a2 / a0),
	};

	static (double cw, double alpha) W( double hz, double q, int sr )
	{
		double w = 2 * Math.PI * Math.Min( hz, sr * 0.45 ) / sr;
		return (Math.Cos( w ), Math.Sin( w ) / (2 * q));
	}

	public static LeadBiquad LowPass( double hz, double q, int sr )
	{
		var (c, a) = W( hz, q, sr );
		return Make( (1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a );
	}

	public static LeadBiquad HighPass( double hz, double q, int sr )
	{
		var (c, a) = W( hz, q, sr );
		return Make( (1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + a, -2 * c, 1 - a );
	}

	public static LeadBiquad BandPass( double hz, double q, int sr )
	{
		var (c, a) = W( hz, q, sr );
		return Make( a, 0, -a, 1 + a, -2 * c, 1 - a );
	}

	public static LeadBiquad Peak( double hz, double q, double db, int sr )
	{
		var (c, a) = W( hz, q, sr );
		double A = Math.Pow( 10, db / 40 );
		return Make( 1 + a * A, -2 * c, 1 - a * A, 1 + a / A, -2 * c, 1 - a / A );
	}
}
