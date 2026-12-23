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
```

### Waylith.IsGamePointer

From `Waylith.dll / Waylith.Windowing.dll` (`out/decompile/Waylith/Waylith.decompiled.cs`)

```csharp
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
```

### Waylith.OnButton

From `Waylith.dll / Waylith.Windowing.dll` (`out/decompile/Waylith/Waylith.decompiled.cs`)

```csharp
OnButton(window, in e, pressed: true);
		}

		void IWindowHandler.OnPointerReleased(IWindow window, in PointerEvent e)
		{
```

### Waylith.Windowing.PointerEvent

signature not found for `PointerEvent` in `out/decompile/Waylith/Waylith.decompiled.cs`

