using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.UI;
using Skafinity.Paint;

namespace Skafinity;

/// <summary>
/// The optional drop-in board for the Skafinity music engine: the whole transport as in-game UI.
/// </summary>
/// <remarks>
/// <para>Add it to a GameObject under a <c>ScreenPanel</c> (or <c>WorldPanel</c>). It finds a
/// <see cref="SkafinityPlayer"/> in the scene, or set <see cref="Player"/>. It ships no launcher:
/// set <see cref="IsOpen"/> (or call <see cref="Toggle"/>) from your game, so it imposes nothing on
/// your HUD. Until you do it draws nothing; <c>skafinity_panel</c> in the console opens it
/// (<see cref="SkafinityCommands"/>).</para>
///
/// <para>It is drawn against the web widget (<c>web/skafinity-element.js</c>) as its design, so the
/// two are one product. The wording and the derived decisions both need live in
/// <see cref="SkafinityBoard"/>; layout is not shared.</para>
///
/// <para>Every panel is built in code and drawn with the engine's <c>Painter</c>
/// (<see cref="Skafinity.Paint"/>): no markup, no stylesheet, and no stock <c>Sandbox.UI</c>
/// control, whose look comes from a stylesheet that does not reach a library's panels. The palette
/// is <see cref="SkafinityTheme"/>, read as it draws.</para>
///
/// <para>The panel tree is built once and every value in it is read as it draws, so the board needs
/// no build hash. It is rebuilt only where its SHAPE follows state: the knob grid, which is the
/// current genre's.</para>
/// </remarks>
public sealed class SkafinityMusicPanel : PanelComponent, Component.DontExecuteOnServer
{
	/// <summary>The player this panel drives. Leave unset to auto-find a <see cref="SkafinityPlayer"/>
	/// in the scene on start.</summary>
	[Property] public SkafinityPlayer Player { get; set; }

	/// <summary>Whether the board is showing. Host-driven: set it from your game, or call
	/// <see cref="Toggle"/>.</summary>
	/// <remarks>Deliberately NOT a <c>[Property]</c>: on a networked (<c>NetworkMode: Snapshot</c>)
	/// GameObject a serialized property rides the late-join snapshot, so a client joining while the
	/// host has the board open would open it too.</remarks>
	public bool IsOpen { get; set; }

	/// <summary>Open/close the board. You can also set <see cref="IsOpen"/> directly.</summary>
	public void Toggle()
	{
		IsOpen = !IsOpen;
		if ( !IsOpen ) _seedInit = false;
	}

	// How many history / look-ahead entries the playlist shows either side of the current song.
	const int QueueBack = 3;
	const int QueueFwd = 5;
	const int QueueRows = QueueBack + 1 + QueueFwd;

	// A DRAG, held. A slider reports every mouse-move, and seeking on each report would restart the
	// stream at every pixel, so the thumb is followed here and the transport is told once the drag
	// has settled — the one-seek-per-gesture the web gets from `change` rather than `input`.
	const float ScrubSettle = 0.2f;

	PaintBox _board;
	PaintOverlay _overlay;
	Panel _vibeSlot;
	PaintTextBox _seedEntry;
	PaintTextBox _jumpEntry;

	string _vibeKey;
	bool _seedInit;
	// The station seed this panel last wrote into the box — what tells a stale box from a typed one.
	string _seedShown;
	// Both copy buttons keep their own label so pressing one doesn't report "copied!" on the other.
	string _copySongLabel = SkafinityBoard.Copy.CopySong;
	string _copyStationLabel = SkafinityBoard.Copy.CopyStation;
	string _msg;
	// The knob grid is closed until asked for. Not a [Property] for the same reason IsOpen is not.
	bool _tinkering;
	bool _saving;
	float _scrubTo = -1f;
	TimeSince _scrubSince;

	// The playlist as of this frame. Rows are fixed and read their entry by index, so a song changing
	// never rebuilds a row under the pointer.
	readonly List<SkafinityPlayer.QueueEntry> _queue = new();

	protected override void OnStart()
	{
		base.OnStart();
		Player ??= Scene.GetAllComponents<SkafinityPlayer>().FirstOrDefault();
		if ( Player == null )
			Log.Warning( "SkafinityMusicPanel: no SkafinityPlayer found in the scene — add one (or set Player)." );
	}

	protected override void OnUpdate()
	{
		if ( !EnsureBuilt() ) return;

		var display = IsOpen ? DisplayMode.Flex : DisplayMode.None;
		if ( _board.Style.Display != display ) _board.Style.Display = display;
		if ( !IsOpen )
		{
			_seedInit = false;
			_overlay.Close();
			return;
		}

		_queue.Clear();
		if ( Player != null ) _queue.AddRange( Player.Timeline( QueueBack, QueueFwd ) );

		// The grid is the genre's, and the genre moves with the song whenever it is rolling.
		var key = _tinkering ? $"{Genre}" : "";
		if ( key != _vibeKey && !_vibeSlot.HasActive )
		{
			_vibeKey = key;
			BuildVibe();
		}

		// The seed box follows the station whenever the station moves out from under it: reroll, a
		// pasted seed and a genre pin all change what the station IS, and a box still showing the
		// previous one reads as a reroll that did nothing. It only ever overwrites text this panel
		// wrote; once somebody has typed, the box is theirs.
		var station = Player?.StationSeed ?? "";
		if ( !_seedInit || ( station != _seedShown && _seedEntry.Text == _seedShown ) )
		{
			_seedEntry.Text = station;
			_seedShown = station;
			_seedInit = true;
		}

		if ( _scrubTo >= 0f && _scrubSince > ScrubSettle )
		{
			var d = Player?.Playhead().Duration ?? 0;
			if ( d > 0 ) Player?.SeekWithin( _scrubTo * d );
			_scrubTo = -1f;
		}

		PaintPanel.SyncTree( _board );
	}

	// ── Building ────────────────────────────────────────────────────────────────────────────────

	// The component's root panel is destroyed whenever the component is disabled, taking the board
	// with it, so the board is rebuilt on the next frame that has a root.
	bool EnsureBuilt()
	{
		if ( _board.IsValid() && _board.Parent.IsValid() ) return true;
		if ( !Panel.IsValid() ) return false;

		// A full-screen layer out of the flow: every PanelComponent under one ScreenPanel is a child
		// of one root, and as flex items they would be laid out side by side. Never PointerEvents.All
		// here — the engine shows the cursor, and takes mouselook away, while any visible panel
		// claims the pointer, so only the board does, and only while it is open.
		var root = Panel;
		root.Style.Position = PositionMode.Absolute;
		root.Style.Left = Length.Pixels( 0 );
		root.Style.Top = Length.Pixels( 0 );
		root.Style.Width = Length.Percent( 100 );
		root.Style.Height = Length.Percent( 100 );
		root.Style.JustifyContent = Justify.Center;
		root.Style.AlignItems = Align.Center;
		root.Style.PointerEvents = PointerEvents.None;

		_board = new PaintBox( () => SkafinityTheme.Bg, () => SkafinityTheme.Edge, 1.5f, 4f );
		_board.Style.Width = Length.Percent( 94 );
		_board.Style.MaxWidth = Length.Pixels( 1180 );
		_board.Style.AlignItems = Align.Stretch;
		_board.Style.PaddingLeft = _board.Style.PaddingRight = Length.Pixels( 14 );
		_board.Style.PaddingTop = _board.Style.PaddingBottom = Length.Pixels( 14 );
		_board.Style.RowGap = Length.Pixels( 14 );
		_board.Style.PointerEvents = PointerEvents.All;
		_board.Style.Display = DisplayMode.None;
		root.AddChild( _board );

		_overlay = new PaintOverlay();
		_vibeKey = null;

		BuildHeader();
		BuildTransport();
		BuildSeed();
		BuildWhatPlays();
		_vibeSlot = Column( 0 );
		_board.AddChild( _vibeSlot );
		BuildPlaylist();
		_board.AddChild( Label( () => _msg ?? "", Look.FsSmall, () => SkafinityTheme.AccentColor, spacing: 1f, collapse: true ) );

		// Last, so it draws over everything before it.
		_board.AddChild( _overlay );
		return true;
	}

	void BuildHeader()
	{
		var row = Row( 8 );
		row.Style.JustifyContent = Justify.SpaceBetween;
		row.AddChild( Label( () => "MUSIC", Look.FsTitle, () => Color.White, bold: true, spacing: 6f ) );
		row.AddChild( new PaintButton( () => "✕", Toggle ) { Ghost = true, FixedWidth = 30f, Height = 30f, FontSize = 16f } );
		_board.AddChild( row );
	}

	// Two rows: the buttons, and the bar that says where in the song they are acting.
	void BuildTransport()
	{
		var col = Column( 8 );

		var row = Row( 8 );
		row.AddChild( new PaintButton( () => SkafinityBoard.Copy.Prev, () => Step( -1 ) )
			{ FixedWidth = 40f, Height = 32f, FontSize = 16f, Tip = () => SkafinityBoard.Copy.PrevTitle } );
		row.AddChild( new PaintButton( () => Playing ? SkafinityBoard.Copy.Pause : SkafinityBoard.Copy.Play, TogglePlay )
			{ Primary = true, FixedWidth = 40f, Height = 32f, FontSize = 16f, Tip = () => SkafinityBoard.Copy.PlayTitle } );
		row.AddChild( new PaintButton( () => SkafinityBoard.Copy.Next, () => Step( 1 ) )
			{ FixedWidth = 40f, Height = 32f, FontSize = 16f, Tip = () => SkafinityBoard.Copy.NextTitle } );

		var now = Row( 0 );
		now.AddChild( Label( () => SkafinityBoard.Copy.NowPlaying, Look.FsBody, () => SkafinityTheme.TextDim ) );
		now.AddChild( Label( () => $"{Player?.N ?? 0}", Look.FsBody, () => SkafinityTheme.Text, bold: true ) );
		now.Style.FlexGrow = 1;
		row.AddChild( now );

		// Playback stalled on the song you skipped to — as opposed to the silent background look-ahead,
		// which nobody needs telling about.
		row.AddChild( Label( () => Player?.IsBuffering == true ? SkafinityBoard.Copy.Generating( Player.N ) : "",
			Look.FsBody, () => SkafinityTheme.AccentColor, collapse: true ) );

		row.AddChild( Label( () => SkafinityBoard.Copy.Volume, Look.FsBody, () => SkafinityTheme.TextDim ) );
		row.AddChild( new PaintSlider( () => Player?.Volume ?? 1f, SetVolume ) { Max = VolumeMax, Step = 0.01f, FixedWidth = 120f } );
		col.AddChild( row );

		// The seek bar. The whole song is already in memory, so a scrub is a stream restart on PCM we
		// are holding rather than a fetch. It goes inert, rather than drawing against a guess, until
		// the song has been rendered and has a length worth stating.
		var seek = Row( 10 );
		seek.AddChild( Label( () => SkafinityBoard.Time( ShownTime( Here ), Known ), Look.FsSmall, () => SkafinityTheme.TextDim, minWidth: 40f ) );
		seek.AddChild( new PaintSlider( () => Known ? ShownRatio( Here ) : 0f, v => Scrub( v, Here.Duration ) )
			{ Disabled = () => !Known, Tip = () => SkafinityBoard.Copy.SeekTitle } );
		seek.AddChild( Label( () => SkafinityBoard.Time( Here.Duration, Known ), Look.FsSmall, () => SkafinityTheme.TextDim, minWidth: 40f, align: TextFlag.RightCenter ) );
		col.AddChild( seek );

		_board.AddChild( col );
	}

	// TWO copy buttons, because "share this" means one of two things and neither can be recovered
	// from the other: the song, with everything it left to chance written down, or the station as
	// it stands, which keeps rolling for whoever is handed it.
	void BuildSeed()
	{
		var row = Row( 8 );
		_seedEntry = new PaintTextBox { Placeholder = SkafinityBoard.Copy.SeedPlaceholder, Submitted = PlayTyped };
		_seedEntry.Style.FlexGrow = 1;
		_seedEntry.Style.FlexShrink = 1;
		_seedEntry.Style.FlexBasis = Length.Pixels( 0 );
		_seedEntry.Style.MinWidth = Length.Pixels( 160 );
		row.AddChild( _seedEntry );
		row.AddChild( new PaintButton( () => SkafinityBoard.Copy.SeedGo, PlayTyped ) { Primary = true } );
		row.AddChild( new PaintButton( () => _copySongLabel, CopySong ) { Tip = () => SkafinityBoard.Copy.CopySongTitle } );
		row.AddChild( new PaintButton( () => _copyStationLabel, CopyStation ) { Tip = () => SkafinityBoard.Copy.CopyStationTitle } );
		_board.AddChild( row );
	}

	// Genre, reroll and shuffle change the seed and tinker only opens the box, so they live on the
	// board itself rather than in the mixer, where they would look like part of it and stay hidden
	// from everyone who never opened it.
	void BuildWhatPlays()
	{
		var row = Row( 8 );
		row.AddChild( Label( () => SkafinityBoard.Copy.Genre, Look.FsBody, () => SkafinityTheme.TextDim, spacing: 2f ) );

		// The choice IS the seed's genre part: "Random" takes it out of the string so every song rolls
		// its own again, and without that entry there is no way back out of a genre once one has been
		// chosen. It reads as selected when nothing is pinned.
		row.AddChild( new PaintChoice( GenreOptions, () => GenreRolling ? 0 : Genre + 1, PickGenre, _overlay ) );

		row.AddChild( new PaintButton( () => SkafinityBoard.Copy.Reroll, RerollStation ) { Tip = () => SkafinityBoard.Copy.RerollTitle } );
		row.AddChild( new PaintButton( () => Shuffling ? SkafinityBoard.Copy.ShuffleOn : SkafinityBoard.Copy.ShuffleOff, ToggleShuffle )
			{ On = () => Shuffling, Tip = () => SkafinityBoard.Copy.ShuffleTitle } );
		row.AddChild( new PaintButton( () => _tinkering ? SkafinityBoard.Copy.TinkerOpen : SkafinityBoard.Copy.Tinker, ToggleTinker )
			{ On = () => _tinkering } );
		_board.AddChild( row );
	}

	// Behind the tinker button. The knobs are the deep end of the toy, and a wall of sliders is
	// otherwise the first thing anybody meets.
	void BuildVibe()
	{
		_overlay.Close();
		_vibeSlot.DeleteChildren( true );
		if ( !_tinkering ) return;

		int genre = Genre;
		var box = Section( SkafinityBoard.Copy.VibeHeading );

		var grid = Column( 10 );
		var head = Row( 16 );
		head.AddChild( Spacer( 68f ) );
		foreach ( var h in SkafinityBoard.ColumnHeaders )
			head.AddChild( Cell( Label( () => h, Look.FsMicro, () => SkafinityTheme.TextDim, spacing: 2f ) ) );
		grid.AddChild( head );

		foreach ( var row in SkafinityBoard.Matrix( genre ) )
		{
			var r = Row( 16 );
			r.Style.AlignItems = Align.FlexStart;
			var voice = row.Voice;
			r.AddChild( Label( () => voice, Look.FsSmall, () => Color.White, bold: true, spacing: 1f, minWidth: 68f ) );
			for ( int col = 0; col < SkafinityBoard.ColumnHeaders.Length; col++ )
			{
				var f = row.Cells[col];
				r.AddChild( Cell( f == null ? null : Knob( genre, f, SkafinityBoard.KnobLabel( f, col ) ) ) );
			}
			grid.AddChild( r );
		}
		box.AddChild( grid );

		// Only when there IS a global knob: a heading over an empty grid reads as a panel that failed
		// to draw something.
		var globals = SkafinityBoard.Globals( genre );
		if ( globals.Count > 0 )
		{
			var rule = new PaintBox( () => SkafinityTheme.Rule, null, 0f, 0f );
			rule.Style.Height = Length.Pixels( 1 );
			box.AddChild( rule );
			box.AddChild( Label( () => SkafinityBoard.Copy.GlobalHeading, Look.FsTiny, () => SkafinityTheme.TextDim, spacing: 2f ) );
			var wrap = Row( 14 );
			wrap.Style.FlexWrap = Wrap.Wrap;
			wrap.Style.RowGap = Length.Pixels( 8 );
			foreach ( var f in globals )
			{
				var k = Knob( genre, f, f.Name );
				k.Style.Width = Length.Percent( 30 );
				wrap.AddChild( k );
			}
			box.AddChild( wrap );
		}

		// The only two buttons that act on the knobs, and they are not two dice. 🎲 always moves every
		// knob, because it draws a fresh vibe and PINS it. ↺ is the way back out — dragging a knob pins
		// the whole vibe, so without it one accidental drag turns an endless station into one song
		// forever — and it is dimmed when there is nothing pinned.
		var actions = Row( 8 );
		actions.AddChild( new PaintButton( () => SkafinityBoard.Copy.VibeRoll, RerollVibe ) { Tip = () => SkafinityBoard.Copy.VibeRollTitle } );
		actions.AddChild( new PaintButton( () => SkafinityBoard.Copy.VibeRandom, RollVibe )
			{ Dim = () => !VibePinned, Tip = () => SkafinityBoard.Copy.VibeRandomTitle } );
		box.AddChild( actions );

		_vibeSlot.AddChild( box );
	}

	// One knob: a name/value line over a slider, or over a choice where the field is one. The whole
	// grid comes from the field metadata for the current genre, so a new genre or a new knob is a pure
	// engine change.
	Panel Knob( int genre, VibeCodec.Field f, string label )
	{
		int idx = SkafinityBoard.FieldIndex( genre, f );
		var knob = Column( 2 );
		knob.AddChild( new KnobHead( label, () => Cfg != null ? f.Display( Cfg ) : "" ) );
		if ( f.Choices != null )
		{
			var choice = new PaintChoice( f.Choices, () => SkafinityBoard.ChoiceIndex( f, Cfg != null ? f.GetNorm( Cfg ) : 0f ),
				k => SetVibe( idx, SkafinityBoard.ChoiceNorm( f, k ) ), _overlay, height: 22f, fontSize: Look.FsSmall );
			// In a column: the column, not a grow, gives it its width.
			choice.Style.FlexBasis = null;
			choice.Style.FlexGrow = 0;
			knob.AddChild( choice );
		}
		else
		{
			// Snapped to the grid the seed encodes, one level per base-36 character.
			float top = VibeCodec.Levels - 1;
			var slider = new PaintSlider( () => MathF.Round( ( Cfg != null ? f.GetNorm( Cfg ) : 0f ) * top ), v => SetVibe( idx, v / top ) )
				{ Max = top, Step = 1f };
			knob.AddChild( slider );
		}
		return knob;
	}

	// Past · now · up next. A row addresses its song by POSITION, its slot on the timeline; the
	// number it SHOWS is the song's index in its own station, and under shuffle those differ.
	void BuildPlaylist()
	{
		var box = Section( SkafinityBoard.Copy.PlaylistHeading );
		var list = Column( 2 );
		for ( int i = 0; i < QueueRows; i++ )
		{
			int at = i;
			list.AddChild( new PlaylistRow( () => at < _queue.Count ? _queue[at] : null,
				p => Player?.SeekTo( p ), p => Save( p ) ) );
		}
		box.AddChild( list );

		var jump = Row( 8 );
		jump.AddChild( Label( () => SkafinityBoard.Copy.JumpTo, Look.FsSmall, () => SkafinityTheme.TextDim ) );
		_jumpEntry = new PaintTextBox { Numeric = true, MaxLength = 9, Submitted = JumpTo };
		_jumpEntry.Style.Width = Length.Pixels( 70 );
		jump.AddChild( _jumpEntry );
		jump.AddChild( new PaintButton( () => SkafinityBoard.Copy.JumpGo, JumpTo ) );
		jump.AddChild( Spacer( 0f, grow: true ) );
		jump.AddChild( new PaintButton( () => _saving ? SkafinityBoard.Copy.ExportBusy : SkafinityBoard.Copy.Export,
			() => Save( Player?.Position ?? 0 ) ) );
		box.AddChild( jump );

		_board.AddChild( box );
	}

	// ── Layout helpers ──────────────────────────────────────────────────────────────────────────
	// A container owns the gap between its children, so no caller sets a margin.

	static Panel Row( float gap )
	{
		var p = new Panel();
		p.Style.FlexDirection = FlexDirection.Row;
		p.Style.AlignItems = Align.Center;
		p.Style.ColumnGap = Length.Pixels( gap );
		p.Style.FlexShrink = 0;
		return p;
	}

	static Panel Column( float gap )
	{
		var p = new Panel();
		p.Style.FlexDirection = FlexDirection.Column;
		p.Style.AlignItems = Align.Stretch;
		p.Style.RowGap = Length.Pixels( gap );
		p.Style.FlexShrink = 0;
		return p;
	}

	static Panel Spacer( float width, bool grow = false )
	{
		var p = new Panel();
		p.Style.Width = Length.Pixels( width );
		p.Style.FlexShrink = 0;
		if ( grow ) p.Style.FlexGrow = 1;
		return p;
	}

	// An equal share of a row: a zero base that grows, so every column is the same width whatever
	// is in it.
	static Panel Cell( Panel content )
	{
		var p = Column( 0 );
		p.Style.FlexBasis = Length.Pixels( 0 );
		p.Style.FlexGrow = 1;
		p.Style.FlexShrink = 1;
		p.Style.MinWidth = Length.Pixels( 0 );
		if ( content != null ) p.AddChild( content );
		return p;
	}

	static PaintBox Section( string heading )
	{
		var box = new PaintBox( () => SkafinityTheme.Cell, () => SkafinityTheme.Rule, 1f );
		box.Style.PaddingLeft = box.Style.PaddingRight = Length.Pixels( 12 );
		box.Style.PaddingTop = box.Style.PaddingBottom = Length.Pixels( 12 );
		box.Style.RowGap = Length.Pixels( 8 );
		box.Style.AlignItems = Align.Stretch;
		box.AddChild( Label( () => heading, Look.FsTiny, () => SkafinityTheme.TextDim, bold: true, spacing: 2f ) );
		return box;
	}

	static PaintLabel Label( Func<string> text, float size, Func<Color> color, bool bold = false, float spacing = 0f,
		bool collapse = false, float minWidth = 0f, TextFlag align = TextFlag.LeftCenter ) =>
		new( text, size, color, bold, spacing ) { Collapse = collapse, MinWidth = minWidth, Align = align };

	// ── State ───────────────────────────────────────────────────────────────────────────────────

	MusicGen.Config Cfg => Player?.EffectiveConfig();
	int Genre => Cfg?.Genre ?? 0;
	SkafinityPlayer.SongPosition Here => Player?.Playhead() ?? default;
	bool Known => Here.Duration > 0;
	bool Playing => Player != null && !Player.IsPaused;
	bool Shuffling => Player?.Shuffle ?? false;
	bool VibePinned => Player?.VibePinned ?? false;
	bool GenreRolling => Player == null || !Player.GenrePinned;

	// Mid-drag the thumb the user is holding wins over the clock; every other moment reads the
	// transport. Both halves have to agree or the label counts up while the thumb sits still.
	float ShownRatio( SkafinityPlayer.SongPosition p ) => _scrubTo >= 0f ? _scrubTo : p.Ratio;
	double ShownTime( SkafinityPlayer.SongPosition p ) => _scrubTo >= 0f ? _scrubTo * p.Duration : p.Time;

	// ── Actions ─────────────────────────────────────────────────────────────────────────────────

	void Scrub( float ratio, double duration )
	{
		if ( duration <= 0 ) return;
		_scrubTo = Math.Clamp( ratio, 0f, 1f );
		_scrubSince = 0;
	}

	void TogglePlay() { Player?.TogglePlay(); _msg = null; }
	void Step( int d ) { Player?.StepN( d ); _msg = null; }
	// Unity gain (0 dB) sits three quarters along the bar, leaving the last quarter as boost.
	const float VolumeMax = 4f / 3f;
	void SetVolume( float v ) { if ( Player != null ) Player.Volume = v; }

	void PlayTyped()
	{
		if ( Player == null ) { _msg = null; return; }
		// A seed that will not parse leaves playback exactly where it was and says why, rather than
		// starting something adjacent to what was typed.
		_msg = Player.PlaySeed( _seedEntry?.Text, out var error )
			? SkafinityBoard.Copy.Playing( Player.CurrentSeed ) : error;
	}

	// This song, with everything it left to chance written down — whoever is handed it hears THIS,
	// not whatever their own station rolls at that index.
	void CopySong()
	{
		try { Clipboard.SetText( Player?.CurrentSeed ?? "" ); _copySongLabel = SkafinityBoard.Copy.Copied; }
		catch { _copySongLabel = "—"; }
	}

	// The seed as it stands: whatever this player left rolling keeps rolling for them too.
	void CopyStation()
	{
		try { Clipboard.SetText( Player?.StationSeed ?? "" ); _copyStationLabel = SkafinityBoard.Copy.Copied; }
		catch { _copyStationLabel = "—"; }
	}

	// Option 0 is Random — the genre is not in the seed, so every song rolls its own.
	static readonly string[] GenreOptions = BuildGenreOptions();
	static string[] BuildGenreOptions()
	{
		var list = new string[VibeCodec.GenreCount + 1];
		list[0] = SkafinityBoard.Copy.GenreRandom;
		for ( int g = 0; g < VibeCodec.GenreCount; g++ ) list[g + 1] = VibeCodec.Genres[g];
		return list;
	}

	void PickGenre( int option )
	{
		if ( Player == null ) return;
		if ( option == 0 ) { Player.RollGenre(); _msg = SkafinityBoard.Copy.GenreUnpinned; return; }
		Player.SetGenre( option - 1 );
		_msg = null;
	}

	// A different SONG, not a different taste: a fresh station at song 0, anything pinned left pinned.
	void RerollStation() { Player?.RerollStation(); _msg = SkafinityBoard.Copy.NewStation; }

	void ToggleShuffle() { if ( Player != null ) Player.SetShuffle( !Player.Shuffle ); _msg = null; }

	void ToggleTinker() { _tinkering = !_tinkering; }

	void SetVibe( int index, float norm )
	{
		if ( index < 0 ) return;
		Player?.SetVibe( index, norm );
		_msg = null;
	}

	// RerollVibe()'s defaults: the genre and the per-instrument volumes stay — the die over the mixer
	// re-voices the band, it does not swap the band or upend the mix you set.
	void RerollVibe() { Player?.RerollVibe(); _msg = SkafinityBoard.Copy.VibeRolled; }

	void RollVibe()
	{
		if ( Player == null || !Player.VibePinned ) return;
		Player.RollVibe();
		_msg = SkafinityBoard.Copy.VibeUnpinned;
	}

	void JumpTo()
	{
		if ( Player == null ) return;
		if ( int.TryParse( _jumpEntry?.Text, out var p ) ) Player.SeekTo( p );
	}

	// Rendering a song outside the cache takes seconds, so the button says so — a save that looks like
	// it did nothing is a save people press again.
	async void Save( int position )
	{
		if ( Player == null || _saving ) return;
		_saving = true;
		try
		{
			var name = await Player.SaveToFileAsync( position );
			_msg = string.IsNullOrEmpty( name ) ? SkafinityBoard.Copy.SaveFailed : SkafinityBoard.Copy.Saved( name );
		}
		finally { _saving = false; }
	}

	// ── Board-only panels ───────────────────────────────────────────────────────────────────────

	// A knob's name and value together at the left, not pushed to opposite ends: spread across a
	// narrow cell they stop reading as one label, and a value hard against the right edge sits closer
	// to the next column's name than to its own.
	sealed class KnobHead : PaintPanel
	{
		readonly string _name;
		readonly Func<string> _value;

		public KnobHead( string name, Func<string> value )
		{
			_name = name;
			_value = value;
			Style.Height = Length.Pixels( Look.Measure( "M", Look.FsMicro ).y );
			Style.FlexShrink = 0;
		}

		protected override void Paint( Painter painter, Rect bounds )
		{
			float x = bounds.Left;
			if ( !string.IsNullOrEmpty( _name ) )
			{
				var w = Look.Measure( _name, Look.FsMicro, spacing: 1f ).x;
				DrawText( painter, new Rect( x, bounds.Top, w, bounds.Height ), _name,
					Look.Style( Look.FsMicro, SkafinityTheme.TextDim, spacing: 1f ) );
				x += w + 5f;
			}
			DrawText( painter, new Rect( x, bounds.Top, MathF.Max( 0f, bounds.Right - x ), bounds.Height ), _value(),
				Look.Style( Look.FsMicro, SkafinityTheme.AccentColor ) );
		}
	}

	// One playlist row, painted whole, with two places to click: the song's number plays it, the
	// arrow at the end exports it.
	sealed class PlaylistRow : PaintPanel
	{
		const float Height = 26f;
		const float LabelLeft = 8f;
		const float LabelWidth = 70f;
		const float StatusWidth = 52f;
		const float DlWidth = 24f;
		const float BarWidth = 46f;

		readonly Func<SkafinityPlayer.QueueEntry?> _entry;
		readonly Action<int> _play;
		readonly Action<int> _save;

		public PlaylistRow( Func<SkafinityPlayer.QueueEntry?> entry, Action<int> play, Action<int> save )
		{
			_entry = entry;
			_play = play;
			_save = save;
			Style.Height = Length.Pixels( Height );
			Style.FlexShrink = 0;
			Style.PointerEvents = PointerEvents.All;
			Tip = () => _entry() is { } e && InDl ? SkafinityBoard.Copy.ExportTitle( e.N ) : null;
		}

		Rect LabelRect => new( LabelLeft, 0f, LabelWidth, Height );
		Rect DlRect => new( LayoutWidth - 6f - DlWidth, ( Height - 22f ) * 0.5f, DlWidth, 22f );
		bool InLabel => HasHovered && Inside( LabelRect, LocalMouse );
		bool InDl => HasHovered && Inside( DlRect, LocalMouse );

		public override void Sync()
		{
			var display = _entry() == null ? DisplayMode.None : DisplayMode.Flex;
			if ( Style.Display != display ) Style.Display = display;
		}

		protected override void OnClick( MousePanelEvent e )
		{
			base.OnClick( e );
			if ( _entry() is not { } q ) return;
			var m = LocalMouse;
			if ( Inside( LabelRect, m ) ) _play( q.Position );
			else if ( Inside( DlRect, m ) ) _save( q.Position );
			e.StopPropagation();
		}

		protected override void Paint( Painter painter, Rect bounds )
		{
			if ( _entry() is not { } e ) return;

			// Brightest first: the song playing now, a song already rendered and waiting, the rest.
			var fill = e.Current ? SkafinityTheme.AccentBg : e.Cached ? SkafinityTheme.CellFillSoft : Color.Transparent;
			if ( fill.a > 0f ) Look.Box( painter, bounds, fill, default, 0f );
			var edge = e.Current ? SkafinityTheme.Pick : e.Progress >= 0 ? SkafinityTheme.Hover : e.Cached ? SkafinityTheme.Busy : Color.Transparent;
			if ( edge.a > 0f ) Look.Box( painter, new Rect( bounds.Left, bounds.Top, 2f, bounds.Height ), edge, default, 0f, 0f );

			// The caret is a column, so every row's number starts at the same x.
			var white = InLabel ? Color.White : new Color( 1f, 1f, 1f, 0.9f );
			var small = Look.Style( Look.FsSmall, white );
			DrawText( painter, new Rect( LabelLeft, 0f, 12f, Height ), SkafinityBoard.RowCaret( e ), small );
			var num = SkafinityBoard.Copy.Hash + e.N;
			DrawText( painter, new Rect( LabelLeft + 12f, 0f, LabelWidth - 12f, Height ), num, small );
			if ( InLabel )
			{
				var m = Look.Measure( num, Look.FsSmall );
				Look.Box( painter, new Rect( LabelLeft + 12f, Height * 0.5f + m.y * 0.4f, m.x, 1f ), white, default, 0f, 0f );
			}

			float statusRight = DlRect.Left - 8f;
			float genreLeft = LabelLeft + LabelWidth + 8f;
			DrawText( painter, new Rect( genreLeft, 0f, MathF.Max( 0f, statusRight - StatusWidth - 8f - genreLeft ), Height ),
				SkafinityBoard.GenreName( e.Genre ), Look.Style( Look.FsTiny, SkafinityTheme.TextDim, spacing: 1f ) );

			if ( e.Progress >= 0 )
			{
				var bar = new Rect( statusRight - BarWidth, Height * 0.5f - 2.5f, BarWidth, 5f );
				Look.Box( painter, bar, SkafinityTheme.Surface, default, 0f );
				Look.Box( painter, new Rect( bar.Left, bar.Top, bar.Width * Math.Clamp( e.Progress, 0f, 1f ), bar.Height ),
					SkafinityTheme.AccentColor, default, 0f );
			}
			else
			{
				DrawText( painter, new Rect( statusRight - StatusWidth, 0f, StatusWidth, Height ), SkafinityBoard.RowStatus( e ),
					Look.Style( Look.FsTiny, SkafinityTheme.TextDim, TextFlag.RightCenter ) );
			}

			var dl = DlRect;
			if ( InDl ) Look.Box( painter, dl, new Color( 1f, 1f, 1f, 0.12f ), default, 0f );
			DrawText( painter, dl, "⬇", Look.Style( Look.FsSmall, SkafinityTheme.TextDim, TextFlag.Center ) );
		}
	}
}
