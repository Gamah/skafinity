using System;
using System.Collections.Generic;

using static Skafinity.Osc;

namespace Skafinity;

// The lead line: a phrase grammar per genre (see LeadStyle), and which instrument sounds it. The
// instruments are the same whatever the grammar, because a trumpet is a trumpet whatever it plays;
// their models are in Synth/Lead*.cs.
//
// Part of the MusicGen engine — see MusicGen.cs.

// ── Lead instrument voices ──
enum Instrument { Trumpet, Sax, Organ, Trombone }

public sealed partial class MusicGen
{
	/// <summary>One lead phrase, in the genre's own grammar.</summary>
	void RenderLeadPhrase( int barTick, int barTicks, int chord, Rng rng, Rng exprRng )
	{
		if ( rng.Chance( _prof.LeadSilence ) ) return;              // the phrase rests
		int span = Math.Max( 1, _prof.LeadPhraseBars ) * barTicks;
		switch ( _prof.Lead )
		{
			case LeadStyle.Shred: RenderShredPhrase( barTick, span, chord, rng, exprRng ); break;
			case LeadStyle.DoubleStop: RenderDoubleStopPhrase( barTick, span, chord, rng, exprRng ); break;
			case LeadStyle.Unison: RenderUnisonPhrase( chord, exprRng ); break;
			// Pop's Hook style is the tune everywhere (see Melody) — where a pop section has no
			// tune to sing it lays out rather than improvising, which is what a drop is.
			case LeadStyle.Hook:
			case LeadStyle.Bluesy: RenderSungPhrase( barTick, span, chord, rng, exprRng, sparse: true ); break;
			default: RenderSungPhrase( barTick, span, chord, rng, exprRng, sparse: false ); break;
		}
	}

	/// <summary>The lead's register, per grammar.
	///
	/// THE MELODY NEEDS AN OCTAVE OF ITS OWN. The comp registers are fixed and known — the rhythm
	/// guitar voices its chord over <c>_rootMidi + 12</c>, the skank and the keys over
	/// <c>+24</c> — so a lead based at +21 or +24 sang its whole line inside the chordal bed and
	/// simply disappeared into it, which no amount of gain fixes. +31 clears the top of that bed
	/// (a full voicing reaches about +31) and the tune's own degrees carry it up from there.
	///
	/// The two exceptions are relational rather than absolute: metal's shred already sat clear at
	/// +26 and ranges far wider than a tune does, and punk's unison IS the riff an octave up, so
	/// its base has to stay one octave over the guitar's <c>_rootMidi + 12</c> or it stops being
	/// a double.</summary>
	// Three octaves for the sung line: the comp registers are fixed and known — the rhythm guitar
	// voices its chord one octave up, the skank and the keys two, a full voicing reaching about
	// two and a half — so a melody at two octaves sings inside that bed and no amount of gain
	// brings it out. Metal's shred ranges far wider than a tune and its own comp sits at the root,
	// so two clears it; punk's unison IS the riff an octave over the guitar's one, so it is two by
	// definition. See Register: these are octaves because a register cannot be anything else.
	int LeadBase() => Register( _prof.Lead switch
	{
		LeadStyle.Shred => 2,
		LeadStyle.Unison => 2,
		_ => 3,
	} );

	// ── Ska-punk (and rock, sparser): a sung line ──
	// Chord-tone locked on the strong beats so it stays consonant, stepping or leaping between
	// them. This is the old generator, kept for the two genres whose lead really is a melody —
	// with ska phrasing its second half as an ANSWER to its first (the horn convention), and rock
	// leaving far more space than it plays.
	void RenderSungPhrase( int barTick, int span, int chord, Rng rng, Rng exprRng, bool sparse )
	{
		int melBase = LeadBase();
		var tones = ChordDegrees( chord );
		int degree = tones[rng.Int( Math.Min( 3, tones.Length ) )];
		bool guitarLead = !_hornLead;
		float amp = guitarLead ? _c.LeadGtrVol * _c.LeadGtrBalance : _c.MelodyVol * _c.MelodyBalance;
		amp *= _midMul;
		float drive = guitarLead ? _c.LeadGtrDrive : _c.MelodyDrive;
		float rest = _c.MelodyRestChance * (sparse ? 1.6f : 1f);
		float tripChance = sparse ? 0f : _c.TripletChance;
		var ex = guitarLead ? Expr( "LEAD GTR" ) : Expr( "LEAD" );
		int prevMidi = NoPrev;

		int t = barTick;
		int half = barTick + span / 2;
		while ( t < barTick + span )
		{
			if ( rng.Chance( rest ) ) { t += Timing.TicksPerEighth; continue; }

			if ( rng.Chance( tripChance ) )
			{
				t = RenderLeadRun( t, chord, degree, melBase, amp, drive, ex, rng, exprRng, ref prevMidi );
				continue;
			}

			int len = (1 + rng.Int( 3 )) * Timing.TicksPerEighth;
			if ( t + len > barTick + span ) len = barTick + span - t;
			bool strong = ((t - barTick) / Timing.TicksPerEighth) % 2 == 0;

			// The answer half of a horn line lands a step lower than the call did — same shape,
			// resolved — rather than re-rolling as if it were a new phrase. That step is meant to
			// leave the chord tone, so it is the one strong beat the sounding snap must not undo.
			bool onChordTone = false;
			if ( strong )
			{
				int answer = t >= half && !sparse ? 1 : 0;
				degree = NearestChordTone( tones, degree ) - answer;
				onChordTone = answer == 0;
			}
			else
			{
				int step = rng.Chance( _c.MelodyLeapChance ) ? (rng.Chance( 0.5f ) ? 3 : -3)
					: (rng.Chance( 0.5f ) ? 1 : -1);
				degree = Math.Clamp( degree + step, _prog[chord] - 3, _prog[chord] + 10 );
			}

			int midi = ScaleMidi( melBase, degree );
			if ( onChordTone ) midi = NearestSoundingTone( midi, chord, t );
			var vc = Roll( ex, midi, prevMidi, exprRng, (float)_time.SpanSeconds( t, len ),
				BendBias( len, (t - barTick) / (float)span ) );
			RenderLeadNote( _time.TickToSample( t ), _time.SpanSamples( t, len * 0.9 ), midi,
				amp * NoteGain( 1f ), _time.SpanSeconds( t, len ) * 0.7, drive, vc );
			prevMidi = midi;
			t += Math.Max( Timing.TicksPerEighth, len );
		}
	}

	/// <summary>Metal: scalar shred. Runs straight up and down the mode across the whole register —
	/// not the sung line's chord-tone hops with a triplet ornament on top.
	///
	/// The run is sixteenths, with BURSTS of thirty-seconds inside it — which is what a run
	/// actually is on a fretboard. A player does not pick every note of a fast line: they pick one
	/// and hammer-on or pull-off the next, or sweep across strings, so a burst costs the hand far
	/// less than its note count suggests and is over before it runs out. That is why the burst is
	/// short and the surrounding line is not, and it is why nothing here gates on the tempo: the
	/// gesture is a handful of notes wherever it lands.</summary>
	void RenderShredPhrase( int barTick, int span, int chord, Rng rng, Rng exprRng )
	{
		int melBase = LeadBase();
		float amp = _c.LeadGtrVol * _c.LeadGtrBalance * _midMul;
		var ex = Expr( "LEAD GTR" );
		int prevMidi = NoPrev;
		int sixteenth = Timing.TicksPerEighth / 2, thirtySecond = Timing.TicksPerEighth / 4;
		int degree = _prog[chord];
		int dir = rng.Chance( 0.5f ) ? 1 : -1;
		int burst = 0;                                    // notes left in the current 32nd flurry

		for ( int t = barTick; t < barTick + span; )
		{
			// This note's value: inside a flurry it is a 32nd, otherwise a 16th — and a flurry
			// always STARTS on a 16th, four to eight notes long, so it reads as an acceleration
			// out of the line rather than as a second tempo.
			int step = burst > 0 ? thirtySecond : sixteenth;
			if ( burst > 0 ) burst--;
			else if ( rng.Chance( 0.18f ) ) burst = 4 + 2 * rng.Int( 3 );

			// A run breathes at the phrase's seams, and turns around when it runs out of register.
			if ( rng.Chance( 0.12f ) ) { dir = -dir; t += step; continue; }
			degree += dir;
			if ( degree > _prog[chord] + 14 || degree < _prog[chord] - 7 ) { dir = -dir; degree += 2 * dir; }
			int midi = ScaleMidi( melBase, degree );
			var vc = Roll( ex, midi, prevMidi, exprRng, (float)_time.SpanSeconds( t, step ),
				BendBias( step, (t - barTick) / (float)span ) );
			RenderLeadNote( _time.TickToSample( t ), _time.SpanSamples( t, step * 0.95 ), midi,
				amp * NoteGain( 1f ), _time.SpanSeconds( t, step ) * 0.8,
				_c.LeadGtrDrive, vc );
			prevMidi = midi;
			t += step;
		}
	}

	/// <summary>Country: a single-note line with double-stops as punctuation — the Telecaster move,
	/// and the reason country's lead reads as country even over the same changes.
	///
	/// PUNCTUATION, not the voice. Harmonising every note in parallel thirds is not a guitar part:
	/// two pitches, held the same length, bent and vibratoed together, is a two-tone horn, and it
	/// leaves no single line for the ear to follow. <see cref="DoubleStopChance"/> is what makes it
	/// a lick.</summary>
	void RenderDoubleStopPhrase( int barTick, int span, int chord, Rng rng, Rng exprRng )
	{
		int melBase = LeadBase();
		float amp = _c.LeadGtrVol * _c.LeadGtrBalance * _midMul;
		var ex = Expr( "LEAD GTR" );
		var tones = ChordDegrees( chord );
		int prevMidi = NoPrev;
		int degree = tones[rng.Int( tones.Length )];

		for ( int t = barTick; t < barTick + span; )
		{
			int len = (1 + rng.Int( 3 )) * Timing.TicksPerEighth;
			if ( t + len > barTick + span ) len = barTick + span - t;
			if ( rng.Chance( 0.25f ) ) { t += len; continue; }       // country leaves space

			int midi = ScaleMidi( melBase, degree );
			var vc = Roll( ex, midi, prevMidi, exprRng, (float)_time.SpanSeconds( t, len ),
				BendBias( len, (t - barTick) / (float)span ) );
			float gain = amp * NoteGain( 1f );
			RenderLeadNote( _time.TickToSample( t ), _time.SpanSamples( t, len * 0.9 ), midi, gain,
				_time.SpanSeconds( t, len ) * 0.75, _c.LeadGtrDrive, vc );
			if ( rng.Chance( DoubleStopChance ) ) EmitDoubleStop( t, len, degree, gain );
			prevMidi = midi;

			degree = rng.Chance( 0.5f ) ? NearestChordTone( tones, degree + (rng.Chance( 0.5f ) ? 2 : -2) )
				: degree + (rng.Chance( 0.5f ) ? 1 : -1);
			// Held inside the phrase's own register. The walk had no bound at all, so a long solo
			// wandered off the top or the bottom of the line it started on and never came back —
			// which is the same "where is the melody" the parallel thirds caused.
			degree = Math.Clamp( degree, _prog[chord] - 3, _prog[chord] + 10 );
			t += Math.Max( Timing.TicksPerEighth, len );
		}
	}

	/// <summary>How often a country lead note is picked as a double-stop rather than played alone.
	/// It is an ornament: on every note it stops being one, and the line stops being a line.</summary>
	const float DoubleStopChance = 0.35f;

	/// <summary>The harmony note of a country double-stop: the diatonic third UNDER the melody
	/// note, picked with it and left to fall away.
	///
	/// UNDER, because the melody has to stay the top line — harmonising above makes the ornament
	/// the highest voice, and the ear follows the top, so the line a listener hears is the harmony
	/// rather than the tune. DRY, because the melody note's bend/scoop/vibrato is a fretting hand
	/// working ONE string: sliding both notes of a dyad in parallel is the horn. And SHORTER,
	/// because it is picked with the melody note, not held alongside it.</summary>
	void EmitDoubleStop( int tick, int lenTicks, int degree, float gain )
		=> RenderLeadNote( _time.TickToSample( tick ), _time.SpanSamples( tick, lenTicks * 0.6 ),
			ScaleMidi( LeadBase(), degree - 2 ), gain * 0.55f,
			_time.SpanSeconds( tick, lenTicks ) * 0.45, _c.LeadGtrDrive, default );

	/// <summary>Punk: unison. When the lead plays at all it doubles the riff an octave up, which
	/// is what a second guitarist in a three-piece actually does. Falls silent when there is no
	/// riff to double (its LeadSilence is high, so that is most phrases anyway).</summary>
	void RenderUnisonPhrase( int chord, Rng exprRng )
	{
		if ( _riffOnsets.Count == 0 ) return;
		int melBase = LeadBase();
		float amp = _c.LeadGtrVol * _c.LeadGtrBalance * _midMul * 0.8f;
		var ex = Expr( "LEAD GTR" );
		int prev = NoPrev;
		foreach ( var h in _riffOnsets )
		{
			if ( h.Value == CompFigure.Mute ) continue;              // the muted chug is not a note
			int midi = ScaleMidi( melBase, _prog[chord] );
			// The unison has no phrase of its own — it is the riff's — so the bar is the phrase.
			var vc = Roll( ex, midi, prev, exprRng, (float)_time.SpanSeconds( h.Tick, h.SpanTicks ),
				BendBias( h.SpanTicks, (h.Tick - _barTick) / (float)_time.BarTicks ) );
			prev = midi;
			RenderLeadNote( _time.TickToSample( h.Tick ), _time.SpanSamples( h.Tick, h.SpanTicks * 0.9 ),
				midi, amp * NoteGain( h.Vel ), _time.SpanSeconds( h.Tick, h.SpanTicks ) * 0.7,
				_c.LeadGtrDrive, vc );
		}
	}

	/// <summary>A run of evenly-spaced notes around the current degree — the sung line's ornament.
	/// Returns the tick the phrase continues from.</summary>
	int RenderLeadRun( int t, int chord, int degree, int melBase, float amp, float drive,
		in Expression ex, Rng rng, Rng exprRng, ref int prevMidi )
	{
		float r = rng.Next();
		int n, spanTicks;
		if ( r < 0.25f ) { n = 2; spanTicks = Timing.TicksPerEighth; }
		else if ( r < 0.50f ) { n = 3; spanTicks = Timing.TicksPerEighth; }
		else if ( r < 0.80f ) { n = 3; spanTicks = Timing.TicksPerBeat; }
		else { n = 3; spanTicks = Timing.TicksPerBeat * 2; }

		int first = ScaleMidi( melBase, Math.Clamp( degree - n / 2, _prog[chord] - 3, _prog[chord] + 10 ) );
		// A run is one gesture of the hand, its notes played straight: a scoop or a glide rolled
		// here would land on every one of them alike. Only the vibrato carries.
		var runVc = new Voicing { VibDepth = Roll( ex, first, prevMidi, exprRng ).VibDepth };
		for ( int k = 0; k < n; k++ )
		{
			int d2 = Math.Clamp( degree + (k - n / 2), _prog[chord] - 3, _prog[chord] + 10 );
			int m2 = ScaleMidi( melBase, d2 );
			// A tuplet divides its own span evenly — it is not warped onto the shuffle grid a
			// second time (see Timing.EvenSpan).
			RenderLeadNote( _time.EvenSpan( t, spanTicks, k / (double)n ),
				_time.SpanSamples( t, spanTicks / (double)n * 0.9 ), m2, amp * NoteGain( 1f ),
				_time.SpanSeconds( t, spanTicks ) / n * 0.85, drive, runVc );
			prevMidi = m2;
		}
		return t + spanTicks;
	}

	/// <summary>The chord tone nearest <paramref name="degree"/>, in degree space.</summary>
	/// <summary>Snap a melody PITCH to the nearest pitch the chord actually sounds.
	///
	/// The melodic view of a chord is diatonic (<see cref="ChordDegrees"/> — the root degree plus
	/// the voicing's offsets) and the SOUNDING one is not: <see cref="Harmony.VoicedTone"/> forces
	/// the fourth and the fifth perfect, because a perfect fourth is what a sus4 IS. Every scale
	/// has one degree whose diatonic fourth is augmented, and on that degree the two views sit a
	/// semitone apart — so a note the composer deliberately resolved to a chord tone arrives a
	/// semitone off the chord, which is the one place a "consonant on the strong beats" melody can
	/// still grind. Snapping in degree space gets the note close; this puts it on the chord.
	///
	/// Pitch is the only view that cannot disagree with what is playing, and because
	/// <see cref="ChordMidis"/> is tick-aware the melody follows a suspension to its resolution
	/// too. Octave is preserved — this moves a note by a semitone or two, never registers.</summary>
	int NearestSoundingTone( int midi, int chord, int tick )
	{
		static int Pc( int x ) => ((x % 12) + 12) % 12;
		int best = midi, bestD = int.MaxValue;
		foreach ( var t in ChordMidis( Register( 0 ), chord, tick ) )
		{
			int up = midi + Pc( Pc( t ) - Pc( midi ) );
			foreach ( var cand in new[] { up, up - 12 } )
			{
				int d = Math.Abs( cand - midi );
				if ( d < bestD ) { bestD = d; best = cand; }
			}
		}
		return best;
	}

	int NearestChordTone( int[] tones, int degree )
	{
		int best = tones[0], bestD = int.MaxValue;
		foreach ( var t in tones )
			for ( int oc = -_scale.Length; oc <= 2 * _scale.Length; oc += _scale.Length )
			{
				int cand = t + oc;
				int dist = Math.Abs( cand - degree );
				if ( dist < bestD ) { bestD = dist; best = cand; }
			}
		return best;
	}

	/// <summary>Per-genre lead level against the kit. The lead carries the tune, so it sits over the
	/// kit rather than level with it, under the suite's "the lead does not dominate" ceiling. Each
	/// instrument model's own Level holds the model to this.</summary>
	float LeadLevel() => _genre switch
	{
		0 => 1.19f,   // ska horn or organ
		1 => 1.69f,   // rock
		2 => 1.535f,  // country: one note, with the odd double-stop under it
		3 => 2.253f,  // metal: it is supposed to be on top
		4 => 1.814f,  // punk: it doubles the guitar, and two of everything is loud
		_ => 1.806f,  // pop: the hook IS the song
	};

	/// <summary>Sound one lead note on the song's lead instrument: the ska horn or organ, a lead
	/// guitar for rock, country, metal and punk, and pop's synth lead.</summary>
	void RenderLeadNote( int at, int dur, int midi, float amp, double decaySec, float drive, in Voicing vc )
	{
		amp *= LeadLevel();
		if ( _hornLead ) { RenderLead( at, dur, midi, amp, decaySec, vc ); return; }
		if ( LeadString.Rigs[_genre].Synth ) { RenderSynthLead( at, dur, midi, amp, decaySec, vc ); return; }
		EmitLead( new LeadNote
		{
			Model = LeadModel.Guitar, Start = at, Dur = dur, Freq = Midi( midi ), Amp = amp,
			Pan = _leadPan, DecaySec = decaySec, Tone = _c.LeadGtrCutoff / LeadGtrToneDefault,
			Drive = MathF.Max( 1f, _c.LeadGtrDrive ), Genre = _genre, VibRate = _c.MelodyVibrato, Vc = vc,
		} );
	}

	/// <summary>The TONE knobs' defaults: each model is fitted at its knob's default, and the knob
	/// scales the model's brightness by its ratio to that.</summary>
	const float LeadGtrToneDefault = 2600f, LeadToneDefault = 3200f;

	/// <summary>Pop's synth lead (Synth/PopSynth.cs): the GLIDE knob's bend-in becomes a glide
	/// from the pitch it leans from, and the expression's vibrato depth becomes the patch's.</summary>
	void RenderSynthLead( int at, int dur, int midi, float amp, double decaySec, in Voicing vc )
	{
		if ( at < 0 || dur <= 0 ) return;
		_events.Add( new NoteEvent { Start = at, Dur = 0, Freq = Midi( midi ), P = new Patch { Amp = amp, Voices = 1 } } );
		var pt = PopTones.Lead[_popLead];
		float freq = Midi( midi ), from = 0f;
		if ( vc.BendSemis != 0f && vc.BendTime > 0f )
		{
			from = freq * MathF.Pow( 2f, vc.BendSemis / 12f );
			pt.Glide = vc.BendTime / 3f;
		}
		pt.VibCents = 1731f * vc.VibDepth;   // a pitch fraction, as cents
		pt.Decay = (float)Math.Max( 0.05, decaySec );
		// One take at the song's lead pan: doubling a solo line into two detuned takes beats on
		// held notes and smears pitch on runs. Width is for the chordal voices.
		float send = LeadGtrSend, cut = _c.LeadGtrCutoff / LeadGtrToneDefault, pan = _leadPan;
		int sr = _sr; uint seed = Seed( at, midi, 2 );
		Defer( at, at + PopSynth.Length( dur, pt, sr ), ( a, b ) => PopSynth.Render( Out( send, a, b ), sr, at, dur, freq,
			amp, 0.8f, cut, pan, from, pt, seed ) );
	}

	// Which voice takes the ska lead — a weighted draw, or the config's override. The draw is
	// taken either way: a knob that decides WHAT plays must not also decide how many values the
	// composer pulls, or overriding the instrument would quietly rewrite the rest of the song.
	Instrument PickInstrument( Rng rng )
	{
		float tw = MathF.Max( 0f, _c.TrumpetWeight ), sw = MathF.Max( 0f, _c.SaxWeight );
		float ow = MathF.Max( 0f, _c.OrganWeight ), bw = MathF.Max( 0f, _c.TromboneWeight );
		float sum = tw + sw + ow + bw;
		float r = rng.Next() * sum;

		if ( _c.ForceInstrument >= 0 && _c.ForceInstrument <= 3 ) return (Instrument)_c.ForceInstrument;
		if ( sum <= 0f ) return Instrument.Trumpet;
		if ( (r -= tw) < 0f ) return Instrument.Trumpet;
		if ( (r -= sw) < 0f ) return Instrument.Sax;
		if ( (r -= ow) < 0f ) return Instrument.Organ;
		return Instrument.Trombone;
	}

	/// <summary>The ska lead: trumpet, sax, trombone (an octave under the line) or organ.</summary>
	void RenderLead( int at, int dur, int midi, float amp, double decaySec, in Voicing vc )
	{
		var model = _lead switch
		{
			Instrument.Trumpet => LeadModel.Trumpet,
			Instrument.Sax => LeadModel.Sax,
			Instrument.Trombone => LeadModel.Trombone,
			_ => LeadModel.Organ,
		};
		// Each wind starts where it speaks when the trumpet does, as a player places a note by
		// when it sounds rather than when the breath starts.
		if ( model != LeadModel.Organ )
			at += (int)((LeadWind.Speak( LeadModel.Trumpet ) - LeadWind.Speak( model )) * _sr);
		EmitLead( new LeadNote
		{
			Model = model, Start = at, Dur = dur, Freq = Midi( model == LeadModel.Trombone ? midi - 12 : midi ),
			Amp = amp, Pan = _leadPan, DecaySec = decaySec, Tone = _c.LeadCutoff / LeadToneDefault,
			VibRate = model == LeadModel.Trombone ? _c.MelodyVibrato * 0.7f : _c.MelodyVibrato, Vc = vc,
		} );
	}

	/// <summary>Record a modelled lead note for the render windows.
	///
	/// The pitched-note queue (<see cref="NoteEvent"/>) carries a subtractive <see cref="Patch"/>
	/// and nothing else, so the note is deferred (<see cref="Defer"/>) rather than queued. A zero-length event with the note's start, pitch and
	/// level still goes on the queue, because the score, the onset and the grid diagnostics read
	/// the lead's notes off it; at zero length the window renderer writes nothing for it.</summary>
	void EmitLead( in LeadNote n )
	{
		if ( n.Start < 0 || n.Dur <= 0 ) return;
		_events.Add( new NoteEvent { Start = n.Start, Dur = 0, Freq = n.Freq, P = new Patch { Amp = n.Amp, Voices = 1 } } );
		var note = n;
		float send = n.Model == LeadModel.Guitar ? LeadGtrSend : MelodySend;
		int sr = _sr;
		Defer( note.Start, note.Start + note.Dur + LeadSynth.Tail( note, sr ),
			( a, b ) => LeadSynth.Render( note, Out( send, a, b ), a, b, sr ) );
	}
}
