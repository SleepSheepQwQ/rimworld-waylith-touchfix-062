# Waylith input — decompiled (v0.0.62)

Decompiled from `dlls/0.0.62/Waylith.dll` and `dlls/0.0.62/Waylith.Windowing.dll` via ilspycmd.

### Waylith.InputState

From `Waylith.dll` (`out/decompile/Waylith/Waylith.decompiled.cs`)

```csharp
public static class InputState
	{
		private static readonly bool[] keyDown = new bool[120];

		private static readonly bool[] keyPressedThisFrame = new bool[120];

		private static readonly bool[] keyReleasedThisFrame = new bool[120];

		private const int ButtonCount = 5;

		private static readonly bool[] buttonDown = new bool[5];

		private static readonly bool[] buttonPressedThisFrame = new bool[5];

		private static readonly bool[] buttonReleasedThisFrame = new bool[5];

		private static readonly List<InputEvent> eventsThisFrame = new List<InputEvent>();

		private static readonly Stack<InputEvent> eventPool = new Stack<InputEvent>();

		private static readonly Stopwatch clock = Stopwatch.StartNew();

		private const double DoubleClickTime = 0.3;

		private const float DoubleClickMaxDist = 6f;

		private static readonly double[] lastClickTime = new double[5];

		private static readonly Vector2[] lastClickPos = new Vector2[5];

		private static readonly int[] consecutiveClicks = new int[5];

		private static float scrollNotchAccumulator;

		private static double lastScrollTime;

		private const double ScrollNotchResetTime = 0.5;

		public static Vector2 MousePosition { get; private set; }

		public static Vector2 MouseDelta { get; private set; }

		public static Vector2 ScrollDelta { get; private set; }

		public static IReadOnlyList<InputEvent> EventsThisFrame => eventsThisFrame;

		public static bool ShiftDown
		{
			get
			{
				if (!keyDown[53])
				{
					return keyDown[54];
				}
				return true;
			}
		}

		public static bool CtrlDown
		{
			get
			{
				if (!keyDown[55])
				{
					return keyDown[56];
				}
				return true;
			}
		}

		public static bool AltDown
		{
			get
			{
				if (!keyDown[57])
				{
					return keyDown[58];
				}
				return true;
			}
		}

		public static bool MetaDown
		{
			get
			{
				if (!keyDown[59])
				{
					return keyDown[60];
				}
				return true;
			}
		}

		public static bool AnyKeyDown
		{
			get
			{
				for (int i = 1; i < keyDown.Length; i++)
				{
					if (keyDown[i])
					{
						return true;
					}
				}
				return false;
			}
		}

		public static event Action<char>? TextInput;

		public static event Action<int, int>? SurroundingTextDeleted;

		public static event Action<TextComposition>? CompositionChanged;

		public static event Action<Key>? KeyRepeated;

		public static bool IsKeyDown(Key key)
		{
			if ((uint)key < 120u)
			{
				return keyDown[(int)key];
			}
			return false;
		}

		public static bool WasKeyPressedThisFrame(Key key)
		{
			if ((uint)key < 120u)
			{
				return keyPressedThisFrame[(int)key];
			}
			return false;
		}

		public static bool WasKeyReleasedThisFrame(Key key)
		{
			if ((uint)key < 120u)
			{
				return keyReleasedThisFrame[(int)key];
			}
			return false;
		}

		public static bool IsMouseButtonDown(MouseButton button)
		{
			if ((uint)button < 5u)
			{
				return buttonDown[(int)button];
			}
			return false;
		}

		public static bool WasMouseButtonPressedThisFrame(MouseButton button)
		{
			if ((uint)button < 5u)
			{
				return buttonPressedThisFrame[(int)button];
			}
			return false;
		}

		public static bool WasMouseButtonReleasedThisFrame(MouseButton button)
		{
			if ((uint)button < 5u)
			{
				return buttonReleasedThisFrame[(int)button];
			}
			return false;
		}

		public static void BeginFrame(bool retainEvents = false)
		{
			MouseDelta = Vector2.Zero;
			if (!retainEvents)
			{
				for (int i = 0; i < eventsThisFrame.Count; i++)
				{
					eventPool.Push(eventsThisFrame[i]);
				}
				eventsThisFrame.Clear();
				Array.Clear(keyPressedThisFrame);
				Array.Clear(keyReleasedThisFrame);
				Array.Clear(buttonPressedThisFrame);
				Array.Clear(buttonReleasedThisFrame);
				ScrollDelta = Vector2.Zero;
			}
		}

		private static InputEvent Acquire(InputEventType type)
		{
			if (eventPool.Count > 0)
			{
				InputEvent inputEvent = eventPool.Pop();
				inputEvent.Reset(type);
				return inputEvent;
			}
			return new InputEvent(type);
		}

		private static void StampModifiers(InputEvent evt)
		{
			evt.shift = ShiftDown;
			evt.control = CtrlDown;
			evt.alt = AltDown;
			evt.command = MetaDown;
		}

		internal static void OnKey(Key key, bool pressed, Nullable editCommand = null)
		{
			if ((uint)key < 120u && key != Key.None && keyDown[(int)key] != pressed)
			{
				keyDown[(int)key] = pressed;
				if (pressed)
				{
					keyPressedThisFrame[(int)key] = true;
				}
				else
				{
					keyReleasedThisFrame[(int)key] = true;
				}
				InputEvent inputEvent = Acquire(pressed ? InputEventType.KeyDown : InputEventType.KeyUp);
				inputEvent.key = key;
				inputEvent.editCommand = editCommand;
				inputEvent.MousePosition = MousePosition;
				StampModifiers(inputEvent);
				eventsThisFrame.Add(inputEvent);
			}
		}

		internal static void OnMouseMove(Vector2 position)
		{
			MouseDelta += position - MousePosition;
			MousePosition = position;
		}

		internal static void OnMouseDelta(Vector2 delta)
		{
			MouseDelta += delta;
		}

		internal static void OnMouseButton(MouseButton button, bool pressed, Vector2 position)
		{
			if ((uint)button >= 5u || buttonDown[(int)button] == pressed)
			{
				return;
			}
			MousePosition = position;
			buttonDown[(int)button] = pressed;
			if (pressed)
			{
				buttonPressedThisFrame[(int)button] = true;
			}
			else
			{
				buttonReleasedThisFrame[(int)button] = true;
			}
			InputEvent inputEvent = Acquire(pressed ? InputEventType.MouseDown : InputEventType.MouseUp);
			inputEvent.mouseButton = button;
			inputEvent.MousePosition = position;
			StampModifiers(inputEvent);
			if (pressed)
			{
				double totalSeconds = clock.Elapsed.TotalSeconds;
				if (totalSeconds - lastClickTime[(int)button] < 0.3 && Vector2.Distance(position, lastClickPos[(int)button]) < 6f)
				{
					consecutiveClicks[(int)button]++;
				}
				else
				{
					consecutiveClicks[(int)button] = 1;
				}
				lastClickTime[(int)button] = totalSeconds;
				lastClickPos[(int)button] = position;
				inputEvent.clickCount = consecutiveClicks[(int)button];
			}
			eventsThisFrame.Add(inputEvent);
		}

		internal static void OnScroll(Vector2 delta, Vector2 position, Vector2? touchpadContentMovement = null)
		{
			MousePosition = position;
			ScrollDelta += delta;
			InputEvent inputEvent = Acquire(InputEventType.ScrollWheel);
			inputEvent.scrollDelta = delta;
			inputEvent.scrollNotches = AccumulateScrollNotches(delta.Y);
			inputEvent.scrollFromTouchpad = touchpadContentMovement.HasValue;
			inputEvent.scrollContentMovement = touchpadContentMovement.GetValueOrDefault();
			inputEvent.MousePosition = position;
			StampModifiers(inputEvent);
			eventsThisFrame.Add(inputEvent);
		}

		internal static void OnGesture(GestureKind kind, GesturePhase phase, float delta, Vector2 translation, Vector2 position)
		{
			//IL_000f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0010: Unknown result type (might be due to invalid IL or missing references)
			//IL_0016: Unknown result type (might be due to invalid IL or missing references)
			//IL_0017: Unknown result type (might be due to invalid IL or missing references)
			MousePosition = position;
			InputEvent inputEvent = Acquire(InputEventType.Gesture);
			inputEvent.gestureKind = kind;
			inputEvent.gesturePhase = phase;
			inputEvent.gestureDelta = delta;
			inputEvent.gestureTranslation = translation;
			inputEvent.MousePosition = position;
			StampModifiers(inputEvent);
			eventsThisFrame.Add(inputEvent);
		}

		private static int AccumulateScrollNotches(float deltaY)
		{
			double totalSeconds = clock.Elapsed.TotalSeconds;
			if (totalSeconds - lastScrollTime > 0.5 || deltaY * scrollNotchAccumulator < 0f)
			{
				scrollNotchAccumulator = 0f;
			}
			lastScrollTime = totalSeconds;
			scrollNotchAccumulator += deltaY;
			int num = (int)scrollNotchAccumulator;
			scrollNotchAccumulator -= num;
			return num;
		}

		internal static void OnTextInput(char character)
		{
			TextInput?.Invoke(character);
		}

		internal static void OnSurroundingTextDeleted(int before, int after)
		{
			SurroundingTextDeleted?.Invoke(before, after);
		}

		internal static void OnCompositionChanged(TextComposition composition)
		{
			CompositionChanged?.Invoke(composition);
		}

		internal static void OnKeyRepeated(Key key)
		{
			KeyRepeated?.Invoke(key);
		}
	}
	public sealed record TextComposition(string Text, int Cursor, Range Selection, CompositionClause[] Clauses);
```

### Waylith.IsGamePointer

From `Waylith.dll / Waylith.Windowing.dll` (`out/decompile/Waylith/Waylith.decompiled.cs`)

```csharp
internal sealed class MainWindowHandler(EngineApplication app) : IWindowHandler
	{
		private static readonly double PixelsPerNotch = (OperatingSystem.IsMacOS() ? 30 : 10);

		private static readonly double LinesPerNotch = ((!OperatingSystem.IsMacOS()) ? 1 : 3);

		void IWindowHandler.OnSurfaceCreated(IWindow window, SurfaceHandle surface)
		{
			app.OnMainSurfaceCreated(window, surface);
		}

		void IWindowHandler.OnSurfaceDestroyed(IWindow window, SurfaceDestroyReason reason)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			app.OnMainSurfaceDestroyed(window, reason);
		}

		bool IWindowHandler.OnCloseRequested(IWindow window)
		{
			app.RequestShutdown("WindowClose");
			return false;
		}

		void IWindowHandler.OnResized(IWindow window, in ResizeEvent e)
		{
			app.OnMainResized(window, in e);
		}

		void IWindowHandler.OnResizeSessionChanged(IWindow window, bool active)
		{
			app.OnMainResizeSessionChanged(active);
		}

		void IWindowHandler.OnMoved(IWindow window, PhysicalPosition outerPosition)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			app.OnMainMoved(window, outerPosition);
		}

		void IWindowHandler.OnStateChanged(IWindow window, WindowStates state)
		{
			app.OnMainStateChanged(window);
		}

		void IWindowHandler.OnRedrawRequested(IWindow window)
		{
			app.OnMainRedrawRequested();
		}

		void IWindowHandler.OnCurrentMonitorChanged(IWindow window, IMonitor? monitor)
		{
			app.OnMainMonitorChanged();
		}

		void IWindowHandler.OnFocusChanged(IWindow window, bool focused)
		{
			EngineWindow.IsFocused = focused;
		}

		void IWindowHandler.OnPointerEntered(IWindow window, in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind == 1)
			{
				EngineWindow.IsHovered = true;
			}
		}

		void IWindowHandler.OnPointerExited(IWindow window, in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind == 1)
			{
				EngineWindow.IsHovered = false;
			}
		}

		void IWindowHandler.OnPointerMoved(IWindow window, in PointerEvent e)
		{
			//IL_000a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0010: Invalid comparison between Unknown and I4
			//IL_002c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0034: Unknown result type (might be due to invalid IL or missing references)
			//IL_0013: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001b: Unknown result type (might be due to invalid IL or missing references)
			if (IsGamePointer(in e))
			{
				ScaledPoint val;
				if ((int)window.PointerConstraint == 2)
				{
					val = e.Delta;
					InputState.OnMouseDelta(ToVector(val.Physical));
				}
				else
				{
					val = e.Position;
					InputState.OnMouseMove(ToVector(val.Physical));
				}
			}
		}

		void IWindowHandler.OnPointerPressed(IWindow window, in PointerEvent e)
		{
			OnButton(window, in e, pressed: true);
		}

		void IWindowHandler.OnPointerReleased(IWindow window, in PointerEvent e)
		{
			OnButton(window, in e, pressed: false);
		}

		void IWindowHandler.OnPointerCanceled(IWindow window, in PointerEvent e)
		{
			if (IsGamePointer(in e))
			{
				InputState.OnMouseButton(MouseButton.Left, pressed: false, InputState.MousePosition);
			}
		}

		private static void OnButton(IWindow window, in PointerEvent e, bool pressed)
		{
			//IL_001a: Unknown result type (might be due to invalid IL or missing references)
			//IL_001f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0023: Unknown result type (might be due to invalid IL or missing references)
			//IL_0030: Unknown result type (might be due to invalid IL or missing references)
			//IL_0036: Invalid comparison between Unknown and I4
			//IL_0039: Unknown result type (might be due to invalid IL or missing references)
			//IL_003e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0042: Unknown result type (might be due to invalid IL or missing references)
			if (!IsGamePointer(in e))
			{
				return;
			}
			Nullable button = e.Button;
			if (!button.HasValue)
			{
				return;
			}
			PointerButton valueOrDefault = button.GetValueOrDefault();
			MouseButton mouseButton = WindowingInputMap.ToMouseButton(valueOrDefault);
			if (mouseButton != MouseButton.None)
			{
				Vector2 vector;
				if ((int)window.PointerConstraint != 2)
				{
					ScaledPoint position = e.Position;
					vector = ToVector(position.Physical);
				}
				else
				{
					vector = InputState.MousePosition;
				}
				Vector2 position2 = vector;
				InputState.OnMouseMove(position2);
				InputState.OnMouseButton(mouseButton, pressed, position2);
			}
		}

		void IWindowHandler.OnScrolled(IWindow window, in ScrollEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0009: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0023: Unknown result type (might be due to invalid IL or missing references)
			//IL_002f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0034: Unknown result type (might be due to invalid IL or missing references)
			//IL_004d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0052: Unknown result type (might be due to invalid IL or missing references)
			//IL_0054: Unknown result type (might be due to invalid IL or missing references)
			//IL_0057: Invalid comparison between Unknown and I4
			//IL_005f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0064: Unknown result type (might be due to invalid IL or missing references)
			//IL_0067: Unknown result type (might be due to invalid IL or missing references)
			//IL_0059: Unknown result type (might be due to invalid IL or missing references)
			//IL_005c: Invalid comparison between Unknown and I4
			//IL_00be: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c4: Invalid comparison between Unknown and I4
			//IL_0090: Unknown result type (might be due to invalid IL or missing references)
			//IL_0095: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d0: Unknown result type (might be due to invalid IL or missing references)
			ScrollDelta delta = e.Delta;
			double num = (((int)delta.Unit == 0) ? LinesPerNotch : PixelsPerNotch);
			delta = e.Delta;
			float x = (float)(delta.X / num);
			delta = e.Delta;
			Vector2 delta2 = new Vector2(x, (float)(delta.Y / num));
			Vector2? touchpadContentMovement = null;
			ScrollSource source = e.Source;
			if ((int)source == 2 || (int)source == 4)
			{
				delta = e.Delta;
				double num2 = (((int)delta.Unit == 0) ? (PixelsPerNotch / LinesPerNotch) : 1.0) * window.ScaleFactor;
				delta = e.Delta;
				float x2 = (float)(delta.X * num2);
				delta = e.Delta;
				touchpadContentMovement = new Vector2(x2, (float)(delta.Y * num2));
			}
			Vector2 vector;
			if ((int)window.PointerConstraint != 2)
			{
				ScaledPoint position = e.Position;
				vector = ToVector(position.Physical);
			}
			else
			{
				vector = InputState.MousePosition;
			}
			Vector2 position2 = vector;
			InputState.OnMouseMove(position2);
			InputState.OnScroll(delta2, position2, touchpadContentMovement);
		}

		void IWindowHandler.OnGesture(IWindow window, in GestureEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			//IL_000a: Unknown result type (might be due to invalid IL or missing references)
			//IL_000f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0012: Unknown result type (might be due to invalid IL or missing references)
			//IL_0025: Unknown result type (might be due to invalid IL or missing references)
			//IL_002b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0037: Invalid comparison between Unknown and I4
			//IL_0049: Unknown result type (might be due to invalid IL or missing references)
			//IL_004e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0051: Unknown result type (might be due to invalid IL or missing references)
			ScaledPoint val;
			Vector2 vector;
			if ((int)window.PointerConstraint != 2)
			{
				val = e.Position;
				vector = ToVector(val.Physical);
			}
			else
			{
				vector = InputState.MousePosition;
			}
			Vector2 position = vector;
			GestureKind kind = e.Kind;
			GesturePhase phase = e.Phase;
			float delta = (float)(((int)e.Kind == 1) ? e.Rotation : e.Scale);
			val = e.Translation;
			InputState.OnGesture(kind, phase, delta, ToVector(val.Physical), position);
		}

		bool IWindowHandler.OnKeyDown(IWindow window, in KeyEvent e)
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0057: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Invalid comparison between Unknown and I4
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0036: Unknown result type (might be due to invalid IL or missing references)
			//IL_0037: Unknown result type (might be due to invalid IL or missing references)
			//IL_003a: Invalid comparison between Unknown and I4
			//IL_003c: Unknown result type (might be due to invalid IL or missing references)
			//IL_003f: Invalid comparison between Unknown and I4
			if (e.IsComposing)
			{
				return false;
			}
			if (IsAltOnly(e.Modifiers))
			{
				if ((int)e.Physical == 1)
				{
					if (!e.IsRepeat)
					{
						TriggerDiagnosticDump();
					}
					return true;
				}
				PhysicalKey physical = e.Physical;
				if ((int)physical == 58 || (int)physical == 102)
				{
					if (!e.IsRepeat)
					{
						app.RequestDisplayModeToggle();
					}
					return true;
				}
			}
			Key key = WindowingInputMap.ToKey(e.Physical);
			if (key == Key.None)
			{
				return false;
			}
			InputState.OnKey(key, pressed: true, e.EditCommand);
			if (e.IsRepeat)
			{
				InputState.OnKeyRepeated(key);
			}
			return false;
		}

		bool IWindowHandler.OnKeyUp(IWindow window, in KeyEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			Key key = WindowingInputMap.ToKey(e.Physical);
			if (key != Key.None)
			{
				InputState.OnKey(key, pressed: false);
			}
			return false;
		}

		void IWindowHandler.OnCompositionUpdated(IWindow window, in CompositionEvent e)
		{
			InputState.OnCompositionChanged(new TextComposition(e.Text.ToString(), e.Cursor, e.Selection, e.Clauses.ToArray()));
		}

		void IWindowHandler.OnTextInput(IWindow window, in TextInputEvent e)
		{
			if (e.DeleteBefore != 0 || e.DeleteAfter != 0 || e.Text.IsEmpty)
			{
				InputState.OnSurroundingTextDeleted(e.DeleteBefore, e.DeleteAfter);
			}
			ReadOnlySpan<char> text = e.Text;
			for (int i = 0; i < text.Length; i++)
			{
				InputState.OnTextInput(text[i]);
			}
		}

		private static bool IsGamePointer(in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind != 1)
			{
				return e.IsPrimary;
			}
			return true;
		}

		private static bool IsAltOnly(Modifiers modifiers)
		{
			//IL_0000: Unknown result type (might be due to invalid IL or missing references)
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0008: Unknown result type (might be due to invalid IL or missing references)
			//IL_000a: Invalid comparison between Unknown and I4
			return (modifiers & (ushort)(~ModifiersExtensions.Locks)) == 4;
		}

		private static Vector2 ToVector(PixelPoint point)
		{
			return new Vector2((float)point.X, (float)point.Y);
		}

		private void TriggerDiagnosticDump()
		{
			try
			{
				Console.Out.WriteLine("[Diagnostics] Dump triggered by Alt+GraveAccent.");
				app.DumpDiagnostics(null, "MainWindowHandler.Alt+GraveAccent");
				string text = app.TryWriteDiagnosticsReport("MainWindowHandler.Alt+GraveAccent");
				if (!string.IsNullOrWhiteSpace(text))
				{
					Console.Out.WriteLine("[Diagnostics] Snapshot written to: " + text);
				}
			}
			catch (Exception value)
			{
				Console.Error.WriteLine($"[Diagnostics] Failed to dump diagnostics: {value}");
			}
		}
	}
```

### Waylith.OnButton

From `Waylith.dll / Waylith.Windowing.dll` (`out/decompile/Waylith/Waylith.decompiled.cs`)

```csharp
internal sealed class MainWindowHandler(EngineApplication app) : IWindowHandler
	{
		private static readonly double PixelsPerNotch = (OperatingSystem.IsMacOS() ? 30 : 10);

		private static readonly double LinesPerNotch = ((!OperatingSystem.IsMacOS()) ? 1 : 3);

		void IWindowHandler.OnSurfaceCreated(IWindow window, SurfaceHandle surface)
		{
			app.OnMainSurfaceCreated(window, surface);
		}

		void IWindowHandler.OnSurfaceDestroyed(IWindow window, SurfaceDestroyReason reason)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			app.OnMainSurfaceDestroyed(window, reason);
		}

		bool IWindowHandler.OnCloseRequested(IWindow window)
		{
			app.RequestShutdown("WindowClose");
			return false;
		}

		void IWindowHandler.OnResized(IWindow window, in ResizeEvent e)
		{
			app.OnMainResized(window, in e);
		}

		void IWindowHandler.OnResizeSessionChanged(IWindow window, bool active)
		{
			app.OnMainResizeSessionChanged(active);
		}

		void IWindowHandler.OnMoved(IWindow window, PhysicalPosition outerPosition)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			app.OnMainMoved(window, outerPosition);
		}

		void IWindowHandler.OnStateChanged(IWindow window, WindowStates state)
		{
			app.OnMainStateChanged(window);
		}

		void IWindowHandler.OnRedrawRequested(IWindow window)
		{
			app.OnMainRedrawRequested();
		}

		void IWindowHandler.OnCurrentMonitorChanged(IWindow window, IMonitor? monitor)
		{
			app.OnMainMonitorChanged();
		}

		void IWindowHandler.OnFocusChanged(IWindow window, bool focused)
		{
			EngineWindow.IsFocused = focused;
		}

		void IWindowHandler.OnPointerEntered(IWindow window, in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind == 1)
			{
				EngineWindow.IsHovered = true;
			}
		}

		void IWindowHandler.OnPointerExited(IWindow window, in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind == 1)
			{
				EngineWindow.IsHovered = false;
			}
		}

		void IWindowHandler.OnPointerMoved(IWindow window, in PointerEvent e)
		{
			//IL_000a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0010: Invalid comparison between Unknown and I4
			//IL_002c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0034: Unknown result type (might be due to invalid IL or missing references)
			//IL_0013: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001b: Unknown result type (might be due to invalid IL or missing references)
			if (IsGamePointer(in e))
			{
				ScaledPoint val;
				if ((int)window.PointerConstraint == 2)
				{
					val = e.Delta;
					InputState.OnMouseDelta(ToVector(val.Physical));
				}
				else
				{
					val = e.Position;
					InputState.OnMouseMove(ToVector(val.Physical));
				}
			}
		}

		void IWindowHandler.OnPointerPressed(IWindow window, in PointerEvent e)
		{
			OnButton(window, in e, pressed: true);
		}

		void IWindowHandler.OnPointerReleased(IWindow window, in PointerEvent e)
		{
			OnButton(window, in e, pressed: false);
		}

		void IWindowHandler.OnPointerCanceled(IWindow window, in PointerEvent e)
		{
			if (IsGamePointer(in e))
			{
				InputState.OnMouseButton(MouseButton.Left, pressed: false, InputState.MousePosition);
			}
		}

		private static void OnButton(IWindow window, in PointerEvent e, bool pressed)
		{
			//IL_001a: Unknown result type (might be due to invalid IL or missing references)
			//IL_001f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0023: Unknown result type (might be due to invalid IL or missing references)
			//IL_0030: Unknown result type (might be due to invalid IL or missing references)
			//IL_0036: Invalid comparison between Unknown and I4
			//IL_0039: Unknown result type (might be due to invalid IL or missing references)
			//IL_003e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0042: Unknown result type (might be due to invalid IL or missing references)
			if (!IsGamePointer(in e))
			{
				return;
			}
			Nullable button = e.Button;
			if (!button.HasValue)
			{
				return;
			}
			PointerButton valueOrDefault = button.GetValueOrDefault();
			MouseButton mouseButton = WindowingInputMap.ToMouseButton(valueOrDefault);
			if (mouseButton != MouseButton.None)
			{
				Vector2 vector;
				if ((int)window.PointerConstraint != 2)
				{
					ScaledPoint position = e.Position;
					vector = ToVector(position.Physical);
				}
				else
				{
					vector = InputState.MousePosition;
				}
				Vector2 position2 = vector;
				InputState.OnMouseMove(position2);
				InputState.OnMouseButton(mouseButton, pressed, position2);
			}
		}

		void IWindowHandler.OnScrolled(IWindow window, in ScrollEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0009: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0023: Unknown result type (might be due to invalid IL or missing references)
			//IL_002f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0034: Unknown result type (might be due to invalid IL or missing references)
			//IL_004d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0052: Unknown result type (might be due to invalid IL or missing references)
			//IL_0054: Unknown result type (might be due to invalid IL or missing references)
			//IL_0057: Invalid comparison between Unknown and I4
			//IL_005f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0064: Unknown result type (might be due to invalid IL or missing references)
			//IL_0067: Unknown result type (might be due to invalid IL or missing references)
			//IL_0059: Unknown result type (might be due to invalid IL or missing references)
			//IL_005c: Invalid comparison between Unknown and I4
			//IL_00be: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c4: Invalid comparison between Unknown and I4
			//IL_0090: Unknown result type (might be due to invalid IL or missing references)
			//IL_0095: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d0: Unknown result type (might be due to invalid IL or missing references)
			ScrollDelta delta = e.Delta;
			double num = (((int)delta.Unit == 0) ? LinesPerNotch : PixelsPerNotch);
			delta = e.Delta;
			float x = (float)(delta.X / num);
			delta = e.Delta;
			Vector2 delta2 = new Vector2(x, (float)(delta.Y / num));
			Vector2? touchpadContentMovement = null;
			ScrollSource source = e.Source;
			if ((int)source == 2 || (int)source == 4)
			{
				delta = e.Delta;
				double num2 = (((int)delta.Unit == 0) ? (PixelsPerNotch / LinesPerNotch) : 1.0) * window.ScaleFactor;
				delta = e.Delta;
				float x2 = (float)(delta.X * num2);
				delta = e.Delta;
				touchpadContentMovement = new Vector2(x2, (float)(delta.Y * num2));
			}
			Vector2 vector;
			if ((int)window.PointerConstraint != 2)
			{
				ScaledPoint position = e.Position;
				vector = ToVector(position.Physical);
			}
			else
			{
				vector = InputState.MousePosition;
			}
			Vector2 position2 = vector;
			InputState.OnMouseMove(position2);
			InputState.OnScroll(delta2, position2, touchpadContentMovement);
		}

		void IWindowHandler.OnGesture(IWindow window, in GestureEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			//IL_000a: Unknown result type (might be due to invalid IL or missing references)
			//IL_000f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0012: Unknown result type (might be due to invalid IL or missing references)
			//IL_0025: Unknown result type (might be due to invalid IL or missing references)
			//IL_002b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0037: Invalid comparison between Unknown and I4
			//IL_0049: Unknown result type (might be due to invalid IL or missing references)
			//IL_004e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0051: Unknown result type (might be due to invalid IL or missing references)
			ScaledPoint val;
			Vector2 vector;
			if ((int)window.PointerConstraint != 2)
			{
				val = e.Position;
				vector = ToVector(val.Physical);
			}
			else
			{
				vector = InputState.MousePosition;
			}
			Vector2 position = vector;
			GestureKind kind = e.Kind;
			GesturePhase phase = e.Phase;
			float delta = (float)(((int)e.Kind == 1) ? e.Rotation : e.Scale);
			val = e.Translation;
			InputState.OnGesture(kind, phase, delta, ToVector(val.Physical), position);
		}

		bool IWindowHandler.OnKeyDown(IWindow window, in KeyEvent e)
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0057: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Invalid comparison between Unknown and I4
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0036: Unknown result type (might be due to invalid IL or missing references)
			//IL_0037: Unknown result type (might be due to invalid IL or missing references)
			//IL_003a: Invalid comparison between Unknown and I4
			//IL_003c: Unknown result type (might be due to invalid IL or missing references)
			//IL_003f: Invalid comparison between Unknown and I4
			if (e.IsComposing)
			{
				return false;
			}
			if (IsAltOnly(e.Modifiers))
			{
				if ((int)e.Physical == 1)
				{
					if (!e.IsRepeat)
					{
						TriggerDiagnosticDump();
					}
					return true;
				}
				PhysicalKey physical = e.Physical;
				if ((int)physical == 58 || (int)physical == 102)
				{
					if (!e.IsRepeat)
					{
						app.RequestDisplayModeToggle();
					}
					return true;
				}
			}
			Key key = WindowingInputMap.ToKey(e.Physical);
			if (key == Key.None)
			{
				return false;
			}
			InputState.OnKey(key, pressed: true, e.EditCommand);
			if (e.IsRepeat)
			{
				InputState.OnKeyRepeated(key);
			}
			return false;
		}

		bool IWindowHandler.OnKeyUp(IWindow window, in KeyEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			Key key = WindowingInputMap.ToKey(e.Physical);
			if (key != Key.None)
			{
				InputState.OnKey(key, pressed: false);
			}
			return false;
		}

		void IWindowHandler.OnCompositionUpdated(IWindow window, in CompositionEvent e)
		{
			InputState.OnCompositionChanged(new TextComposition(e.Text.ToString(), e.Cursor, e.Selection, e.Clauses.ToArray()));
		}

		void IWindowHandler.OnTextInput(IWindow window, in TextInputEvent e)
		{
			if (e.DeleteBefore != 0 || e.DeleteAfter != 0 || e.Text.IsEmpty)
			{
				InputState.OnSurroundingTextDeleted(e.DeleteBefore, e.DeleteAfter);
			}
			ReadOnlySpan<char> text = e.Text;
			for (int i = 0; i < text.Length; i++)
			{
				InputState.OnTextInput(text[i]);
			}
		}

		private static bool IsGamePointer(in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind != 1)
			{
				return e.IsPrimary;
			}
			return true;
		}

		private static bool IsAltOnly(Modifiers modifiers)
		{
			//IL_0000: Unknown result type (might be due to invalid IL or missing references)
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0008: Unknown result type (might be due to invalid IL or missing references)
			//IL_000a: Invalid comparison between Unknown and I4
			return (modifiers & (ushort)(~ModifiersExtensions.Locks)) == 4;
		}

		private static Vector2 ToVector(PixelPoint point)
		{
			return new Vector2((float)point.X, (float)point.Y);
		}

		private void TriggerDiagnosticDump()
		{
			try
			{
				Console.Out.WriteLine("[Diagnostics] Dump triggered by Alt+GraveAccent.");
				app.DumpDiagnostics(null, "MainWindowHandler.Alt+GraveAccent");
				string text = app.TryWriteDiagnosticsReport("MainWindowHandler.Alt+GraveAccent");
				if (!string.IsNullOrWhiteSpace(text))
				{
					Console.Out.WriteLine("[Diagnostics] Snapshot written to: " + text);
				}
			}
			catch (Exception value)
			{
				Console.Error.WriteLine($"[Diagnostics] Failed to dump diagnostics: {value}");
			}
		}
	}
```

### Waylith.Windowing.PointerEvent

From `Waylith.Windowing.dll` (`out/decompile/Waylith/Waylith.decompiled.cs`)

```csharp
internal sealed class MainWindowHandler(EngineApplication app) : IWindowHandler
	{
		private static readonly double PixelsPerNotch = (OperatingSystem.IsMacOS() ? 30 : 10);

		private static readonly double LinesPerNotch = ((!OperatingSystem.IsMacOS()) ? 1 : 3);

		void IWindowHandler.OnSurfaceCreated(IWindow window, SurfaceHandle surface)
		{
			app.OnMainSurfaceCreated(window, surface);
		}

		void IWindowHandler.OnSurfaceDestroyed(IWindow window, SurfaceDestroyReason reason)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			app.OnMainSurfaceDestroyed(window, reason);
		}

		bool IWindowHandler.OnCloseRequested(IWindow window)
		{
			app.RequestShutdown("WindowClose");
			return false;
		}

		void IWindowHandler.OnResized(IWindow window, in ResizeEvent e)
		{
			app.OnMainResized(window, in e);
		}

		void IWindowHandler.OnResizeSessionChanged(IWindow window, bool active)
		{
			app.OnMainResizeSessionChanged(active);
		}

		void IWindowHandler.OnMoved(IWindow window, PhysicalPosition outerPosition)
		{
			//IL_0007: Unknown result type (might be due to invalid IL or missing references)
			app.OnMainMoved(window, outerPosition);
		}

		void IWindowHandler.OnStateChanged(IWindow window, WindowStates state)
		{
			app.OnMainStateChanged(window);
		}

		void IWindowHandler.OnRedrawRequested(IWindow window)
		{
			app.OnMainRedrawRequested();
		}

		void IWindowHandler.OnCurrentMonitorChanged(IWindow window, IMonitor? monitor)
		{
			app.OnMainMonitorChanged();
		}

		void IWindowHandler.OnFocusChanged(IWindow window, bool focused)
		{
			EngineWindow.IsFocused = focused;
		}

		void IWindowHandler.OnPointerEntered(IWindow window, in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind == 1)
			{
				EngineWindow.IsHovered = true;
			}
		}

		void IWindowHandler.OnPointerExited(IWindow window, in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind == 1)
			{
				EngineWindow.IsHovered = false;
			}
		}

		void IWindowHandler.OnPointerMoved(IWindow window, in PointerEvent e)
		{
			//IL_000a: Unknown result type (might be due to invalid IL or missing references)
			//IL_0010: Invalid comparison between Unknown and I4
			//IL_002c: Unknown result type (might be due to invalid IL or missing references)
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0034: Unknown result type (might be due to invalid IL or missing references)
			//IL_0013: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001b: Unknown result type (might be due to invalid IL or missing references)
			if (IsGamePointer(in e))
			{
				ScaledPoint val;
				if ((int)window.PointerConstraint == 2)
				{
					val = e.Delta;
					InputState.OnMouseDelta(ToVector(val.Physical));
				}
				else
				{
					val = e.Position;
					InputState.OnMouseMove(ToVector(val.Physical));
				}
			}
		}

		void IWindowHandler.OnPointerPressed(IWindow window, in PointerEvent e)
		{
			OnButton(window, in e, pressed: true);
		}

		void IWindowHandler.OnPointerReleased(IWindow window, in PointerEvent e)
		{
			OnButton(window, in e, pressed: false);
		}

		void IWindowHandler.OnPointerCanceled(IWindow window, in PointerEvent e)
		{
			if (IsGamePointer(in e))
			{
				InputState.OnMouseButton(MouseButton.Left, pressed: false, InputState.MousePosition);
			}
		}

		private static void OnButton(IWindow window, in PointerEvent e, bool pressed)
		{
			//IL_001a: Unknown result type (might be due to invalid IL or missing references)
			//IL_001f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0023: Unknown result type (might be due to invalid IL or missing references)
			//IL_0030: Unknown result type (might be due to invalid IL or missing references)
			//IL_0036: Invalid comparison between Unknown and I4
			//IL_0039: Unknown result type (might be due to invalid IL or missing references)
			//IL_003e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0042: Unknown result type (might be due to invalid IL or missing references)
			if (!IsGamePointer(in e))
			{
				return;
			}
			Nullable button = e.Button;
			if (!button.HasValue)
			{
				return;
			}
			PointerButton valueOrDefault = button.GetValueOrDefault();
			MouseButton mouseButton = WindowingInputMap.ToMouseButton(valueOrDefault);
			if (mouseButton != MouseButton.None)
			{
				Vector2 vector;
				if ((int)window.PointerConstraint != 2)
				{
					ScaledPoint position = e.Position;
					vector = ToVector(position.Physical);
				}
				else
				{
					vector = InputState.MousePosition;
				}
				Vector2 position2 = vector;
				InputState.OnMouseMove(position2);
				InputState.OnMouseButton(mouseButton, pressed, position2);
			}
		}

		void IWindowHandler.OnScrolled(IWindow window, in ScrollEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0009: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0023: Unknown result type (might be due to invalid IL or missing references)
			//IL_002f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0034: Unknown result type (might be due to invalid IL or missing references)
			//IL_004d: Unknown result type (might be due to invalid IL or missing references)
			//IL_0052: Unknown result type (might be due to invalid IL or missing references)
			//IL_0054: Unknown result type (might be due to invalid IL or missing references)
			//IL_0057: Invalid comparison between Unknown and I4
			//IL_005f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0064: Unknown result type (might be due to invalid IL or missing references)
			//IL_0067: Unknown result type (might be due to invalid IL or missing references)
			//IL_0059: Unknown result type (might be due to invalid IL or missing references)
			//IL_005c: Invalid comparison between Unknown and I4
			//IL_00be: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c4: Invalid comparison between Unknown and I4
			//IL_0090: Unknown result type (might be due to invalid IL or missing references)
			//IL_0095: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a2: Unknown result type (might be due to invalid IL or missing references)
			//IL_00a7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
			//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
			//IL_00d0: Unknown result type (might be due to invalid IL or missing references)
			ScrollDelta delta = e.Delta;
			double num = (((int)delta.Unit == 0) ? LinesPerNotch : PixelsPerNotch);
			delta = e.Delta;
			float x = (float)(delta.X / num);
			delta = e.Delta;
			Vector2 delta2 = new Vector2(x, (float)(delta.Y / num));
			Vector2? touchpadContentMovement = null;
			ScrollSource source = e.Source;
			if ((int)source == 2 || (int)source == 4)
			{
				delta = e.Delta;
				double num2 = (((int)delta.Unit == 0) ? (PixelsPerNotch / LinesPerNotch) : 1.0) * window.ScaleFactor;
				delta = e.Delta;
				float x2 = (float)(delta.X * num2);
				delta = e.Delta;
				touchpadContentMovement = new Vector2(x2, (float)(delta.Y * num2));
			}
			Vector2 vector;
			if ((int)window.PointerConstraint != 2)
			{
				ScaledPoint position = e.Position;
				vector = ToVector(position.Physical);
			}
			else
			{
				vector = InputState.MousePosition;
			}
			Vector2 position2 = vector;
			InputState.OnMouseMove(position2);
			InputState.OnScroll(delta2, position2, touchpadContentMovement);
		}

		void IWindowHandler.OnGesture(IWindow window, in GestureEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			//IL_000a: Unknown result type (might be due to invalid IL or missing references)
			//IL_000f: Unknown result type (might be due to invalid IL or missing references)
			//IL_0012: Unknown result type (might be due to invalid IL or missing references)
			//IL_0025: Unknown result type (might be due to invalid IL or missing references)
			//IL_002b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0037: Invalid comparison between Unknown and I4
			//IL_0049: Unknown result type (might be due to invalid IL or missing references)
			//IL_004e: Unknown result type (might be due to invalid IL or missing references)
			//IL_0051: Unknown result type (might be due to invalid IL or missing references)
			ScaledPoint val;
			Vector2 vector;
			if ((int)window.PointerConstraint != 2)
			{
				val = e.Position;
				vector = ToVector(val.Physical);
			}
			else
			{
				vector = InputState.MousePosition;
			}
			Vector2 position = vector;
			GestureKind kind = e.Kind;
			GesturePhase phase = e.Phase;
			float delta = (float)(((int)e.Kind == 1) ? e.Rotation : e.Scale);
			val = e.Translation;
			InputState.OnGesture(kind, phase, delta, ToVector(val.Physical), position);
		}

		bool IWindowHandler.OnKeyDown(IWindow window, in KeyEvent e)
		{
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			//IL_0057: Unknown result type (might be due to invalid IL or missing references)
			//IL_0018: Unknown result type (might be due to invalid IL or missing references)
			//IL_001e: Invalid comparison between Unknown and I4
			//IL_0031: Unknown result type (might be due to invalid IL or missing references)
			//IL_0036: Unknown result type (might be due to invalid IL or missing references)
			//IL_0037: Unknown result type (might be due to invalid IL or missing references)
			//IL_003a: Invalid comparison between Unknown and I4
			//IL_003c: Unknown result type (might be due to invalid IL or missing references)
			//IL_003f: Invalid comparison between Unknown and I4
			if (e.IsComposing)
			{
				return false;
			}
			if (IsAltOnly(e.Modifiers))
			{
				if ((int)e.Physical == 1)
				{
					if (!e.IsRepeat)
					{
						TriggerDiagnosticDump();
					}
					return true;
				}
				PhysicalKey physical = e.Physical;
				if ((int)physical == 58 || (int)physical == 102)
				{
					if (!e.IsRepeat)
					{
						app.RequestDisplayModeToggle();
					}
					return true;
				}
			}
			Key key = WindowingInputMap.ToKey(e.Physical);
			if (key == Key.None)
			{
				return false;
			}
			InputState.OnKey(key, pressed: true, e.EditCommand);
			if (e.IsRepeat)
			{
				InputState.OnKeyRepeated(key);
			}
			return false;
		}

		bool IWindowHandler.OnKeyUp(IWindow window, in KeyEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			Key key = WindowingInputMap.ToKey(e.Physical);
			if (key != Key.None)
			{
				InputState.OnKey(key, pressed: false);
			}
			return false;
		}

		void IWindowHandler.OnCompositionUpdated(IWindow window, in CompositionEvent e)
		{
			InputState.OnCompositionChanged(new TextComposition(e.Text.ToString(), e.Cursor, e.Selection, e.Clauses.ToArray()));
		}

		void IWindowHandler.OnTextInput(IWindow window, in TextInputEvent e)
		{
			if (e.DeleteBefore != 0 || e.DeleteAfter != 0 || e.Text.IsEmpty)
			{
				InputState.OnSurroundingTextDeleted(e.DeleteBefore, e.DeleteAfter);
			}
			ReadOnlySpan<char> text = e.Text;
			for (int i = 0; i < text.Length; i++)
			{
				InputState.OnTextInput(text[i]);
			}
		}

		private static bool IsGamePointer(in PointerEvent e)
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0007: Invalid comparison between Unknown and I4
			if ((int)e.Kind != 1)
			{
				return e.IsPrimary;
			}
			return true;
		}

		private static bool IsAltOnly(Modifiers modifiers)
		{
			//IL_0000: Unknown result type (might be due to invalid IL or missing references)
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0008: Unknown result type (might be due to invalid IL or missing references)
			//IL_000a: Invalid comparison between Unknown and I4
			return (modifiers & (ushort)(~ModifiersExtensions.Locks)) == 4;
		}

		private static Vector2 ToVector(PixelPoint point)
		{
			return new Vector2((float)point.X, (float)point.Y);
		}

		private void TriggerDiagnosticDump()
		{
			try
			{
				Console.Out.WriteLine("[Diagnostics] Dump triggered by Alt+GraveAccent.");
				app.DumpDiagnostics(null, "MainWindowHandler.Alt+GraveAccent");
				string text = app.TryWriteDiagnosticsReport("MainWindowHandler.Alt+GraveAccent");
				if (!string.IsNullOrWhiteSpace(text))
				{
					Console.Out.WriteLine("[Diagnostics] Snapshot written to: " + text);
				}
			}
			catch (Exception value)
			{
				Console.Error.WriteLine($"[Diagnostics] Failed to dump diagnostics: {value}");
			}
		}
	}
```

