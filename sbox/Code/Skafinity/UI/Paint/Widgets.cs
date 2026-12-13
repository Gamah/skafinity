using System;
using Sandbox;
using Sandbox.UI;

namespace Skafinity.Paint;

/// <summary>A container that paints a rounded fill and border behind its children, which the engine
/// lays out from <see cref="Panel.Style"/> as usual.</summary>
public class PaintBox : PaintPanel
{
	readonly Func<Color> _fill;
	readonly Func<Color> _border;
	readonly float _borderWidth;
	readonly float _radius;

	public PaintBox( Func<Color> fill, Func<Color> border, float borderWidth, float radius = Look.Radius )
	{
		_fill = fill;
		_border = border;
		_borderWidth = borderWidth;
		_radius = radius;
		Style.FlexDirection = FlexDirection.Column;
		Style.FlexShrink = 0;
	}

	protected override void Paint( Painter painter, Rect bounds ) =>
		Look.Box( painter, bounds, _fill(), _border?.Invoke() ?? Color.Transparent, _borderWidth, _radius );
}

/// <summary>One line of text, sized to itself.</summary>
public class PaintLabel : PaintPanel
{
	readonly Func<string> _text;
	readonly Func<Color> _color;
	readonly float _size;
	readonly bool _bold;
	readonly float _spacing;

	/// <summary>Takes no room at all while the text is empty.</summary>
	public bool Collapse { get; init; }
	/// <summary>The narrowest it gets, so a column of these lines up.</summary>
	public float MinWidth { get; init; }
	public TextFlag Align { get; init; } = TextFlag.LeftCenter;

	string _shown;

	public PaintLabel( Func<string> text, float size, Func<Color> color, bool bold = false, float spacing = 0f )
	{
		_text = text;
		_size = size;
		_color = color;
		_bold = bold;
		_spacing = spacing;
		Style.FlexShrink = 0;
	}

	public override void Sync()
	{
		var t = _text() ?? "";
		if ( t == _shown ) return;
		_shown = t;

		var m = Look.Measure( t, _size, _bold, _spacing );
		Style.Width = Length.Pixels( MathF.Max( m.x, MinWidth ) );
		Style.Height = Length.Pixels( m.y );
		if ( Collapse ) Style.Display = t.Length == 0 ? DisplayMode.None : DisplayMode.Flex;
	}

	protected override void Paint( Painter painter, Rect bounds ) =>
		DrawText( painter, bounds, _shown, Look.Style( _size, _color(), Align, _bold, _spacing ) );
}

/// <summary>A clickable label in a filled box. Its width follows its label unless fixed.</summary>
public class PaintButton : PaintPanel
{
	readonly Func<string> _label;
	readonly Action _pressed;

	/// <summary>A toggle that is on: the accent fill and the selected border.</summary>
	public Func<bool> On { get; init; }
	/// <summary>Nothing to do: dimmed rather than hidden, so it keeps its place and its tooltip.</summary>
	public Func<bool> Dim { get; init; }
	/// <summary>The accent fill and a bold label, always.</summary>
	public bool Primary { get; init; }
	/// <summary>The close button's look: a neutral wash rather than a themed cell.</summary>
	public bool Ghost { get; init; }
	public float FixedWidth { get; init; }
	public float Height { get; init; } = 30f;
	public float FontSize { get; init; } = Look.FsBody;

	string _shown;

	public PaintButton( Func<string> label, Action pressed )
	{
		_label = label;
		_pressed = pressed;
		Style.FlexShrink = 0;
		Style.PointerEvents = PointerEvents.All;
		Style.Cursor = "pointer";
	}

	public override void Sync()
	{
		var t = _label() ?? "";
		if ( t == _shown ) return;
		_shown = t;
		Style.Width = Length.Pixels( FixedWidth > 0f ? FixedWidth : Look.Measure( t, FontSize, Primary ).x + 28f );
		Style.Height = Length.Pixels( Height );
	}

	protected override void Paint( Painter painter, Rect bounds )
	{
		bool on = On?.Invoke() == true;
		bool dim = Dim?.Invoke() == true;

		if ( Ghost )
		{
			Look.Box( painter, bounds, new Color( 1f, 1f, 1f, HasHovered ? 0.2f : 0.08f ), default, 0f );
			DrawText( painter, bounds, _shown,
				Look.Style( FontSize, new Color( 1f, 1f, 1f, HasHovered ? 1f : 0.6f ), TextFlag.Center, bold: true ) );
			return;
		}

		using var _ = painter.Scope();
		if ( dim ) painter.Opacity = 0.45f;

		// The fill is themed and the border is neutral, so hover feedback is a border.
		var border = on ? SkafinityTheme.Pick : HasHovered && !dim ? SkafinityTheme.Hover : Color.Transparent;
		Look.Box( painter, bounds, on || Primary ? SkafinityTheme.AccentBg : SkafinityTheme.Cell, border, 2f );
		DrawText( painter, bounds, _shown, Look.Style( FontSize, SkafinityTheme.Text, TextFlag.Center, Primary ) );
	}

	protected override void OnClick( MousePanelEvent e )
	{
		base.OnClick( e );
		_pressed?.Invoke();
		e.StopPropagation();
	}
}

/// <summary>A draggable slider: a trough, the accent fill and a thumb.</summary>
/// <remarks>The drag is <see cref="Panel.HasActive"/>: the UI system keeps it on the pressed panel
/// until release, wherever the pointer has got to by then.</remarks>
public class PaintSlider : PaintPanel
{
	/// <summary>Height of the control, and of the pointer target with it — the track is a thin line
	/// inside it, because a 6px-tall thing is not something anybody can hit.</summary>
	public const float Height = 24f;
	const float TrackHeight = 6f;
	const float ThumbSize = 14f;
	// The thumb is centred on its value, so half of it hangs off each end of the track.
	const float EndInset = 8f;

	readonly Func<float> _value;
	readonly Action<float> _changed;

	public float Min { get; init; }
	public float Max { get; init; } = 1f;
	/// <summary>Round to this; 0 is continuous. The vibe's knobs step by 1, because the seed encodes
	/// one level per base-36 character and a slider must not land between two.</summary>
	public float Step { get; init; }
	/// <summary>Dimmed and inert: the seek bar before the song has a length to draw against.</summary>
	public Func<bool> Disabled { get; init; }
	/// <summary>Width in layout pixels; 0 takes the slack of a row or the width of a column.</summary>
	public float FixedWidth { get; init; }

	// What the thumb shows mid-drag. The caller may apply a value later than it is reported (the seek
	// bar waits for the drag to settle), and the thumb must not jump back meanwhile.
	float _held;
	bool _disabled;
	bool _synced;

	public PaintSlider( Func<float> value, Action<float> changed )
	{
		_value = value;
		_changed = changed;
		Style.Height = Length.Pixels( Height );
		Style.PointerEvents = PointerEvents.All;
	}

	public override void Sync()
	{
		if ( !_synced )
		{
			_synced = true;
			if ( FixedWidth > 0f )
			{
				Style.Width = Length.Pixels( FixedWidth );
				Style.FlexShrink = 0;
			}
			else if ( Parent?.Style.FlexDirection != FlexDirection.Column )
			{
				// A zero base that grows takes the slack of its row. In a column the column stretches
				// it to its own width instead, and a zero base there would be a zero HEIGHT.
				Style.FlexBasis = Length.Pixels( 0 );
				Style.MinWidth = Length.Pixels( 40 );
				Style.FlexGrow = 1;
				Style.FlexShrink = 1;
			}
			Style.FlexShrink ??= 0;
		}
		else if ( ( Disabled?.Invoke() == true ) == _disabled ) return;

		_disabled = Disabled?.Invoke() == true;
		Style.PointerEvents = _disabled ? PointerEvents.None : PointerEvents.All;
	}

	float Fraction( float v ) => Max > Min ? Math.Clamp( ( v - Min ) / ( Max - Min ), 0f, 1f ) : 0f;

	protected override void OnMouseDown( MousePanelEvent e )
	{
		base.OnMouseDown( e );
		if ( _disabled ) return;
		Take();
		e.StopPropagation();
	}

	protected override void OnMouseMove( MousePanelEvent e )
	{
		base.OnMouseMove( e );
		if ( _disabled || !HasActive ) return;
		Take();
		e.StopPropagation();
	}

	// The pointer → a value, measured against the TRACK so its ends are the ends of the line drawn.
	void Take()
	{
		var span = LayoutWidth - EndInset * 2f;
		if ( span <= 0f ) return;
		float t = Math.Clamp( ( LocalMouse.x - EndInset ) / span, 0f, 1f );
		float v = Min + ( Max - Min ) * t;
		if ( Step > 0f ) v = MathF.Round( v / Step ) * Step;
		if ( v == _held && HasActive ) return;
		_held = v;
		_changed?.Invoke( v );
	}

	protected override void Paint( Painter painter, Rect bounds )
	{
		float f = Fraction( HasActive ? _held : _value() );
		var accent = SkafinityTheme.AccentColor;

		using var _ = painter.Scope();
		if ( _disabled ) painter.Opacity = 0.4f;

		var track = new Rect( bounds.Left + EndInset, bounds.Center.y - TrackHeight * 0.5f,
			MathF.Max( 0f, bounds.Width - EndInset * 2f ), TrackHeight );
		Look.Box( painter, track, SkafinityTheme.Trough, default, 0f, TrackHeight * 0.5f );
		if ( f > 0f )
			Look.Box( painter, new Rect( track.Left, track.Top, track.Width * f, track.Height ), accent, default, 0f, TrackHeight * 0.5f );

		painter.Fill = accent;
		painter.Circle( new Vector2( track.Left + track.Width * f, track.Center.y ), ThumbSize * 0.5f );
	}
}

/// <summary>
/// A one-line text box, drawn, with no <c>TextEntry</c> behind it: the box, the text, a caret, and a
/// placeholder while it is empty.
/// </summary>
/// <remarks>
/// <para>Input is the engine's own focus route [SOURCE: sbox-public Panel.Input.cs and
/// InputEventQueue.cs, read 2026-12-05]: <see cref="Panel.AcceptsFocus"/> plus <c>Focus()</c> make it
/// the panel the input queue ticks, which then calls <see cref="OnKeyTyped(char)"/> for characters,
/// <see cref="OnButtonTyped"/> for keys, and on Ctrl+V reads the OS clipboard and calls
/// <see cref="OnPaste"/>. Ctrl+C asks <see cref="GetClipboardValue"/> and writes the answer to the OS
/// clipboard. There is no clipboard read for game code outside that path, so a "paste" button is not
/// possible.</para>
///
/// <para>The one piece of selection rebuilt is select-all, because the seed box opens holding the
/// current station and a pasted seed has to replace it rather than append to it. Focusing the box
/// selects everything, and so does a double-click; typing, pasting or Backspace replace the selection,
/// and a click inside a focused box drops it. A movable caret, key repeat and IME are not rebuilt.</para>
/// </remarks>
public class PaintTextBox : PaintPanel
{
	/// <summary>What is in the box.</summary>
	public string Text { get; set; } = "";
	public string Placeholder { get; init; } = "";
	public int MaxLength { get; init; } = 128;
	/// <summary>Digits only.</summary>
	public bool Numeric { get; init; }
	/// <summary>Run on Enter.</summary>
	public Action Submitted { get; init; }

	bool _all;
	RealTimeSince _focusedAt;

	public PaintTextBox()
	{
		AcceptsFocus = true;
		Style.Height = Length.Pixels( 28 );
		Style.FlexShrink = 0;
		Style.PointerEvents = PointerEvents.All;
		Style.Cursor = "text";
	}

	bool Allowed( char c ) => !char.IsControl( c ) && ( !Numeric || char.IsDigit( c ) );

	void Insert( string s )
	{
		if ( _all ) { Text = ""; _all = false; }
		foreach ( var c in s )
		{
			if ( Text.Length >= MaxLength ) break;
			if ( Allowed( c ) ) Text += c;
		}
	}

	public override void OnKeyTyped( char k )
	{
		if ( Allowed( k ) ) Insert( k.ToString() );
	}

	public override void OnButtonTyped( ButtonEvent e )
	{
		if ( !e.Pressed ) { base.OnButtonTyped( e ); return; }

		switch ( e.Button )
		{
			case "backspace":
				if ( _all ) { Text = ""; _all = false; }
				else if ( Text.Length > 0 ) Text = Text.Substring( 0, Text.Length - 1 );
				return;
			case "enter":
			case "pad_enter":
				_all = false;
				Submitted?.Invoke();
				return;
			case "escape":
				_all = false;
				Blur();
				return;
		}

		base.OnButtonTyped( e );
	}

	public override void OnPaste( string text )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		// One line, trimmed: a seed copied out of a chat message often brings a newline with it.
		Insert( text.Replace( "\r", "" ).Split( '\n' )[0].Trim() );
	}

	public override string GetClipboardValue( bool cut )
	{
		var t = Text;
		if ( cut ) { Text = ""; _all = false; }
		return t;
	}

	protected override void OnFocus( PanelEvent e )
	{
		base.OnFocus( e );
		_all = Text.Length > 0;
		_focusedAt = 0;
	}

	protected override void OnBlur( PanelEvent e )
	{
		base.OnBlur( e );
		_all = false;
	}

	protected override void OnClick( MousePanelEvent e )
	{
		base.OnClick( e );
		// The press that focused the box keeps the selection it made; a later click drops it.
		if ( !HasFocus ) Focus();
		else if ( _focusedAt > 0.3f ) _all = false;
		e.StopPropagation();
	}

	protected override void OnDoubleClick( MousePanelEvent e )
	{
		base.OnDoubleClick( e );
		_all = Text.Length > 0;
	}

	protected override void Paint( Painter painter, Rect bounds )
	{
		Look.Box( painter, bounds, SkafinityTheme.Surface,
			HasFocus ? SkafinityTheme.Hover : new Color( 1f, 1f, 1f, 0.15f ), 2f );

		var inner = new Rect( bounds.Left + 10f, bounds.Top, MathF.Max( 0f, bounds.Width - 20f ), bounds.Height );
		bool empty = Text.Length == 0;
		var m = Look.Measure( Text, Look.FsBody );

		if ( _all && !empty )
			Look.Box( painter, new Rect( inner.Left - 2f, inner.Center.y - m.y * 0.5f, MathF.Min( m.x + 4f, inner.Width + 4f ), m.y ),
				SkafinityTheme.AccentBg, default, 0f );

		DrawText( painter, inner, empty ? Placeholder : Text,
			Look.Style( Look.FsBody, empty ? SkafinityTheme.TextDim : Color.White ) );

		if ( !HasFocus || _all ) return;
		if ( MathF.Cos( RealTime.Now * MathF.Tau ) <= -0.2f ) return;
		painter.Fill = SkafinityTheme.AccentColor;
		painter.Stroke = Stroke.None;
		painter.Rect( new Rect( inner.Left + MathF.Min( m.x, inner.Width ), inner.Center.y - Look.FsBody * 0.6f, 1.5f, Look.FsBody * 1.2f ) );
	}
}

/// <summary>
/// Pick one of a fixed set of options: a row of buttons when they fit the width this control is
/// given, a dropdown when they do not.
/// </summary>
/// <remarks>
/// The control takes its row's slack (a zero base that grows) and never sizes itself from its mode,
/// so the width it measures cannot flip the mode it draws in. The dropdown's list is drawn by
/// <see cref="PaintOverlay"/>, above everything else on the board.
/// </remarks>
public class PaintChoice : PaintPanel
{
	const float Gap = 4f;
	const float Pad = 20f;
	const float Arrow = 16f;
	/// <summary>The dropdown box stops growing here, so it reads as a control rather than a bar.</summary>
	const float DropMax = 180f;

	internal readonly string[] Options;
	readonly Func<int> _selected;
	readonly Action<int> _picked;
	readonly PaintOverlay _overlay;
	internal readonly float FontSize;
	internal readonly float RowHeight;

	readonly float[] _widths;
	readonly float _rowWidth;
	readonly float _dropMin;

	public PaintChoice( string[] options, Func<int> selected, Action<int> picked, PaintOverlay overlay,
		float height = 28f, float fontSize = Look.FsBody )
	{
		Options = options;
		_selected = selected;
		_picked = picked;
		_overlay = overlay;
		FontSize = fontSize;
		RowHeight = height;

		_widths = new float[options.Length];
		float widest = 0f;
		for ( int i = 0; i < options.Length; i++ )
		{
			var w = Look.Measure( options[i], fontSize ).x;
			_widths[i] = w + Pad;
			_rowWidth += _widths[i] + ( i > 0 ? Gap : 0f );
			widest = MathF.Max( widest, w );
		}
		_dropMin = widest + Pad + Arrow;

		Style.Height = Length.Pixels( height );
		Style.FlexBasis = Length.Pixels( 0 );
		Style.FlexGrow = 1;
		Style.FlexShrink = 1;
		Style.MinWidth = Length.Pixels( _dropMin );
		Style.PointerEvents = PointerEvents.All;
		Style.Cursor = "pointer";
	}

	internal int Selected => _selected();
	internal void Pick( int i ) { if ( i >= 0 && i < Options.Length ) _picked?.Invoke( i ); }

	bool RowMode => LayoutWidth >= _rowWidth;

	/// <summary>The closed dropdown's box, in this panel's layout pixels.</summary>
	internal Rect DropRect => new( 0f, 0f, Math.Clamp( LayoutWidth, _dropMin, MathF.Max( _dropMin, DropMax ) ), RowHeight );

	int SegmentAt( float x )
	{
		float left = 0f;
		for ( int i = 0; i < _widths.Length; i++ )
		{
			if ( x >= left && x < left + _widths[i] ) return i;
			left += _widths[i] + Gap;
		}
		return -1;
	}

	protected override void OnClick( MousePanelEvent e )
	{
		base.OnClick( e );
		if ( RowMode ) Pick( SegmentAt( LocalMouse.x ) );
		else _overlay?.Open( this );
		e.StopPropagation();
	}

	protected override void Paint( Painter painter, Rect bounds )
	{
		int sel = Selected;

		if ( RowMode )
		{
			int hover = HasHovered ? SegmentAt( LocalMouse.x ) : -1;
			float left = bounds.Left;
			for ( int i = 0; i < Options.Length; i++ )
			{
				var r = new Rect( left, bounds.Top, _widths[i], bounds.Height );
				var border = i == sel ? SkafinityTheme.Pick : i == hover ? SkafinityTheme.Hover : Color.Transparent;
				Look.Box( painter, r, i == sel ? SkafinityTheme.AccentBg : SkafinityTheme.Cell, border, 2f );
				DrawText( painter, r, Options[i], Look.Style( FontSize, SkafinityTheme.Text, TextFlag.Center, i == sel ) );
				left += _widths[i] + Gap;
			}
			return;
		}

		var box = DropRect;
		bool open = _overlay?.IsOpenFor( this ) == true;
		Look.Box( painter, box, SkafinityTheme.Cell, open || HasHovered ? SkafinityTheme.Hover : Color.Transparent, 2f );
		var text = new Rect( box.Left + Pad * 0.5f, box.Top, MathF.Max( 0f, box.Width - Pad * 0.5f - Arrow ), box.Height );
		DrawText( painter, text, sel >= 0 && sel < Options.Length ? Options[sel] : "", Look.Style( FontSize, SkafinityTheme.Text ) );
		DrawText( painter, new Rect( box.Right - Arrow - 4f, box.Top, Arrow, box.Height ), "▾",
			Look.Style( FontSize, SkafinityTheme.TextDim, TextFlag.Center ) );
	}
}

/// <summary>
/// The board's top layer: an open dropdown's list, and the tooltip. It covers the board and takes the
/// pointer only while a list is open, so a click anywhere else closes the list rather than landing on
/// whatever is under it.
/// </summary>
public class PaintOverlay : PaintPanel
{
	/// <summary>How long the pointer rests on a control before its tooltip shows.</summary>
	const float TipDelay = 0.5f;
	const float TipMaxWidth = 360f;

	PaintChoice _open;

	public PaintOverlay()
	{
		Style.Position = PositionMode.Absolute;
		Style.Left = Length.Pixels( 0 );
		Style.Top = Length.Pixels( 0 );
		Style.Width = Length.Percent( 100 );
		Style.Height = Length.Percent( 100 );
		Style.ZIndex = 100;
		Style.PointerEvents = PointerEvents.None;
	}

	public bool IsOpenFor( PaintChoice c ) => _open == c;

	public void Open( PaintChoice c )
	{
		_open = c;
		Style.PointerEvents = PointerEvents.All;
	}

	public void Close()
	{
		_open = null;
		Style.PointerEvents = PointerEvents.None;
	}

	public override void Sync()
	{
		if ( _open != null && !_open.IsValid() ) Close();
	}

	// The open list, in this panel's layout pixels: under its control, or above it when there is not
	// room below.
	Rect ListRect( out Rect anchor )
	{
		var drop = _open.DropRect;
		var at = ( _open.Box.Rect.Position - Box.Rect.Position ) / Scale;
		anchor = new Rect( at.x + drop.Left, at.y + drop.Top, drop.Width, drop.Height );
		float h = _open.RowHeight * _open.Options.Length;
		float top = anchor.Bottom + 2f;
		if ( top + h > Box.Rect.Height / Scale && anchor.Top - 2f - h >= 0f ) top = anchor.Top - 2f - h;
		return new Rect( anchor.Left, top, anchor.Width, h );
	}

	protected override void OnClick( MousePanelEvent e )
	{
		base.OnClick( e );
		if ( _open != null )
		{
			var list = ListRect( out _ );
			var m = LocalMouse;
			if ( Inside( list, m ) ) _open.Pick( (int)( ( m.y - list.Top ) / _open.RowHeight ) );
		}
		Close();
		e.StopPropagation();
	}

	protected override void Paint( Painter painter, Rect bounds )
	{
		if ( _open != null ) PaintList( painter );
		PaintTip( painter, bounds );
	}

	void PaintList( Painter painter )
	{
		var list = ListRect( out _ );
		Look.Box( painter, list, SkafinityTheme.Bg, SkafinityTheme.Hover, 1.5f );
		var m = LocalMouse;
		int sel = _open.Selected;
		for ( int i = 0; i < _open.Options.Length; i++ )
		{
			var r = new Rect( list.Left, list.Top + i * _open.RowHeight, list.Width, _open.RowHeight );
			if ( i == sel ) Look.Box( painter, r, SkafinityTheme.AccentBg, default, 0f );
			else if ( Inside( r, m ) ) Look.Box( painter, r, SkafinityTheme.CellFillSoft, default, 0f );
			DrawText( painter, new Rect( r.Left + 10f, r.Top, MathF.Max( 0f, r.Width - 20f ), r.Height ), _open.Options[i],
				Look.Style( _open.FontSize, SkafinityTheme.Text, TextFlag.LeftCenter, i == sel ) );
		}
	}

	void PaintTip( Painter painter, Rect bounds )
	{
		var p = Hovered;
		if ( _open != null || p == null || !p.IsValid() || !p.HasHovered || HoveredSince < TipDelay ) return;
		var text = p.Tip?.Invoke();
		if ( string.IsNullOrEmpty( text ) ) return;

		var lines = Wrap( text, Look.FsSmall, MathF.Min( TipMaxWidth, bounds.Width - 16f ) );
		float w = 0f, lineH = Look.Measure( "M", Look.FsSmall ).y;
		foreach ( var l in lines ) w = MathF.Max( w, Look.Measure( l, Look.FsSmall ).x );

		var size = new Vector2( w + 16f, lineH * lines.Count + 10f );
		var at = LocalMouse + new Vector2( 12f, 18f );
		at.x = Math.Clamp( at.x, 0f, MathF.Max( 0f, bounds.Width - size.x ) );
		if ( at.y + size.y > bounds.Height ) at.y = LocalMouse.y - size.y - 6f;

		var r = new Rect( at.x, at.y, size.x, size.y );
		Look.Box( painter, r, SkafinityTheme.Bg, SkafinityTheme.Hover, 1f );
		var style = Look.Style( Look.FsSmall, SkafinityTheme.Text );
		for ( int i = 0; i < lines.Count; i++ )
			DrawText( painter, new Rect( r.Left + 8f, r.Top + 5f + i * lineH, w, lineH ), lines[i], style );
	}

	// Greedy word wrap against measured widths. Text is wrapped here rather than by the engine so that
	// the box drawn behind it is measured from the same lines that are drawn in it.
	static System.Collections.Generic.List<string> Wrap( string text, float size, float max )
	{
		var lines = new System.Collections.Generic.List<string>();
		var line = "";
		foreach ( var word in text.Split( ' ' ) )
		{
			var next = line.Length == 0 ? word : line + " " + word;
			if ( line.Length > 0 && Look.Measure( next, size ).x > max )
			{
				lines.Add( line );
				line = word;
			}
			else line = next;
		}
		if ( line.Length > 0 ) lines.Add( line );
		return lines;
	}
}
