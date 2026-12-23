# Host input stubs — decompiled (v0.0.62)

Decompiled from `dlls/0.0.62/UnityStubs.dll` via ilspycmd.

### UnityEngine.Input (UnityStubs.dll)

From `UnityStubs.dll` (`out/decompile/UnityStubs/UnityStubs.decompiled.cs`)

```csharp
public class Input
	{
		private static readonly Dictionary<string, KeyCode> KeyNames = new Dictionary<string, KeyCode>
		{
			["backspace"] = KeyCode.Backspace,
			["tab"] = KeyCode.Tab,
			["return"] = KeyCode.Return,
			["escape"] = KeyCode.Escape,
			["space"] = KeyCode.Space,
			["delete"] = KeyCode.Delete,
			["insert"] = KeyCode.Insert,
			["home"] = KeyCode.Home,
			["end"] = KeyCode.End,
			["page up"] = KeyCode.PageUp,
			["page down"] = KeyCode.PageDown,
			["up"] = KeyCode.UpArrow,
			["down"] = KeyCode.DownArrow,
			["left"] = KeyCode.LeftArrow,
			["right"] = KeyCode.RightArrow,
			["left shift"] = KeyCode.LeftShift,
			["right shift"] = KeyCode.RightShift,
			["left ctrl"] = KeyCode.LeftControl,
			["right ctrl"] = KeyCode.RightControl,
			["left alt"] = KeyCode.LeftAlt,
			["right alt"] = KeyCode.RightAlt,
			["left cmd"] = KeyCode.LeftApple,
			["right cmd"] = KeyCode.RightApple,
			["[+]"] = KeyCode.KeypadPlus,
			["[-]"] = KeyCode.KeypadMinus,
			["[*]"] = KeyCode.KeypadMultiply,
			["[/]"] = KeyCode.KeypadDivide,
			["[.]"] = KeyCode.KeypadPeriod,
			["enter"] = KeyCode.KeypadEnter,
			["`"] = KeyCode.BackQuote,
			[","] = KeyCode.Comma,
			["."] = KeyCode.Period,
			["/"] = KeyCode.Slash,
			[";"] = KeyCode.Semicolon,
			["'"] = KeyCode.Quote,
			["="] = KeyCode.Equals,
			["-"] = KeyCode.Minus,
			["["] = KeyCode.LeftBracket,
			["]"] = KeyCode.RightBracket,
			["\\"] = KeyCode.Backslash
		};

		public static string compositionString => ImeComposition.Text;

		public static Vector3 mousePosition
		{
			get
			{
				Vector2 vector = Mouse.current?.position.ReadValue() ?? Vector2.zero;
				return new Vector3(vector.x, vector.y, 0f);
			}
		}

		public static bool mousePresent => Mouse.current != null;

		public static bool simulateMouseWithTouches => false;

		public static int touchCount => 0;

		public static bool anyKey
		{
			get
			{
				Keyboard current = Keyboard.current;
				if (current == null || !current.anyKey.isPressed)
				{
					return AnyMouseButtonPressed();
				}
				return true;
			}
		}

		public static bool anyKeyDown
		{
			get
			{
				Keyboard current = Keyboard.current;
				if (current == null || !current.anyKey.WasPressedThisFrame)
				{
					return AnyMouseButtonDown();
				}
				return true;
			}
		}

		public static Vector2 mouseScrollDelta => Mouse.current?.scroll.ReadValue() ?? Vector2.zero;

		public static Vector2 compositionCursorPos
		{
			set
			{
				ImeComposition.SetCandidatePos(GuiBackend.Current?.GuiToScreenPoint(value) ?? value);
			}
		}

		public static IMECompositionMode imeCompositionMode
		{
			get
			{
				return ImeComposition.Mode;
			}
			set
			{
				ImeComposition.Mode = value;
			}
		}

		internal static void get_mousePosition_Injected(out Vector3 ret)
		{
			ret = mousePosition;
		}

		private static bool AnyMouseButtonPressed()
		{
			for (int i = 0; i < 7; i++)
			{
				if (GetMouseButton(i))
				{
					return true;
				}
			}
			return false;
		}

		private static bool AnyMouseButtonDown()
		{
			for (int i = 0; i < 7; i++)
			{
				if (GetMouseButtonDown(i))
				{
					return true;
				}
			}
			return false;
		}

		public static bool GetKey(KeyCode key)
		{
			if (!SwallowedByTextField(key))
			{
				return GetKeyRaw(key);
			}
			return false;
		}

		public static bool GetKeyDown(KeyCode key)
		{
			if (!SwallowedByTextField(key))
			{
				return GetKeyDownRaw(key);
			}
			return false;
		}

		public static bool GetKeyUp(KeyCode key)
		{
			if (!SwallowedByTextField(key))
			{
				return GetKeyUpRaw(key);
			}
			return false;
		}

		public static bool GetKey(string name)
		{
			return GetKey(KeyCodeFromName(name));
		}

		public static bool GetKeyDown(string name)
		{
			return GetKeyDown(KeyCodeFromName(name));
		}

		public static bool GetKeyUp(string name)
		{
			return GetKeyUp(KeyCodeFromName(name));
		}

		internal static bool GetKeyRaw(KeyCode key)
		{
			if (!IsPressed(key))
			{
				return IsPressed(MacCommandAlias(key));
			}
			return true;
		}

		internal static bool GetKeyDownRaw(KeyCode key)
		{
			if (!WasPressed(key))
			{
				return WasPressed(MacCommandAlias(key));
			}
			return true;
		}

		internal static bool GetKeyUpRaw(KeyCode key)
		{
			if (!WasReleased(key))
			{
				return WasReleased(MacCommandAlias(key));
			}
			return true;
		}

		internal static bool GetKeyRepeatRaw(KeyCode key)
		{
			if (!WasRepeated(key))
			{
				return WasRepeated(MacCommandAlias(key));
			}
			return true;
		}

		private static bool IsPressed(KeyCode key)
		{
			if (TryGetKeyControl(key, out var control))
			{
				return control.isPressed;
			}
			return false;
		}

		private static bool WasPressed(KeyCode key)
		{
			if (TryGetKeyControl(key, out var control))
			{
				return control.WasPressedThisFrame;
			}
			return false;
		}

		private static bool WasReleased(KeyCode key)
		{
			if (TryGetKeyControl(key, out var control))
			{
				return control.WasReleasedThisFrame;
			}
			return false;
		}

		private static bool WasRepeated(KeyCode key)
		{
			if (TryGetKeyControl(key, out var control))
			{
				return control.WasRepeatedThisFrame;
			}
			return false;
		}

		private static KeyCode MacCommandAlias(KeyCode key)
		{
			if (!OperatingSystem.IsMacOS())
			{
				return KeyCode.None;
			}
			return key switch
			{
				KeyCode.LeftControl => KeyCode.LeftApple, 
				KeyCode.RightControl => KeyCode.RightApple, 
				_ => KeyCode.None, 
			};
		}

		private static bool SwallowedByTextField(KeyCode key)
		{
			bool flag;
			switch (key)
			{
			case KeyCode.RightShift:
			case KeyCode.LeftShift:
			case KeyCode.RightControl:
			case KeyCode.LeftControl:
			case KeyCode.RightAlt:
			case KeyCode.LeftAlt:
			case KeyCode.RightApple:
			case KeyCode.LeftApple:
			case KeyCode.LeftWindows:
			case KeyCode.RightWindows:
			case KeyCode.Mouse0:
			case KeyCode.Mouse1:
			case KeyCode.Mouse2:
			case KeyCode.Mouse3:
			case KeyCode.Mouse4:
			case KeyCode.Mouse5:
			case KeyCode.Mouse6:
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return TextFocus.Consumes(key);
			}
			return false;
		}

		private static KeyCode KeyCodeFromName(string name)
		{
			ArgumentNullException.ThrowIfNull(name, "name");
			if (name.Length == 1)
			{
				char c = name[0];
				if (c >= 'a' && c <= 'z')
				{
					return (KeyCode)(97 + (c - 97));
				}
				if (c >= '0' && c <= '9')
				{
					return (KeyCode)(48 + (c - 48));
				}
			}
			if (name.Length == 3 && name[0] == '[' && name[2] == ']')
			{
				char c2 = name[1];
				if (c2 >= '0' && c2 <= '9')
				{
					return (KeyCode)(256 + (name[1] - 48));
				}
			}
			int length = name.Length;
			if ((length == 2 || length == 3) && name[0] == 'f' && int.TryParse(name.AsSpan(1), out var result) && result >= 1 && result <= 15)
			{
				return (KeyCode)(282 + (result - 1));
			}
			if (name.Length == 7 && name.StartsWith("mouse ", StringComparison.Ordinal))
			{
				char c2 = name[6];
				if (c2 >= '0' && c2 <= '6')
				{
					return (KeyCode)(323 + (name[6] - 48));
				}
			}
			if (!KeyNames.TryGetValue(name, out var value))
			{
				throw new ArgumentException("Input Key named: " + name + " is unknown");
			}
			return value;
		}

		public static bool GetMouseButton(int button)
		{
			Mouse current = Mouse.current;
			if (current == null)
			{
				return false;
			}
			return current.GetButtonControl(button)?.isPressed == true;
		}

		public static bool GetMouseButtonDown(int button)
		{
			Mouse current = Mouse.current;
			if (current == null)
			{
				return false;
			}
			return current.GetButtonControl(button)?.WasPressedThisFrame == true;
		}

		public static bool GetMouseButtonUp(int button)
		{
			Mouse current = Mouse.current;
			if (current == null)
			{
				return false;
			}
			return current.GetButtonControl(button)?.WasReleasedThisFrame == true;
		}

		public static float GetAxis(string axisName)
		{
			switch (axisName)
			{
			case "Horizontal":
				return Axis(KeyCode.D, KeyCode.RightArrow) - Axis(KeyCode.A, KeyCode.LeftArrow);
			case "Vertical":
				return Axis(KeyCode.W, KeyCode.UpArrow) - Axis(KeyCode.S, KeyCode.DownArrow);
			case "Mouse X":
				return Mouse.current?.delta.ReadValue().x ?? 0f;
			case "Mouse Y":
				return Mouse.current?.delta.ReadValue().y ?? 0f;
			case "Mouse ScrollWheel":
				return mouseScrollDelta.y;
			default:
				StubWarner.LogStub("GetAxis", "D:\\Workspaces\\rimworld-builds\\RimWorldWaylith\\UnityStubs\\Input.cs", 139);
				return 0f;
			}
			static float Axis(KeyCode a, KeyCode b)
			{
				if (!GetKey(a) && !GetKey(b))
				{
					return 0f;
				}
				return 1f;
			}
		}

		public static float GetAxisRaw(string axisName)
		{
			return GetAxis(axisName);
		}

		public static Touch GetTouch(int index)
		{
			StubWarner.LogStub("GetTouch", "D:\\Workspaces\\rimworld-builds\\RimWorldWaylith\\UnityStubs\\Input.cs", 154);
			return default;
		}

		private static bool TryGetKeyControl(KeyCode keyCode, out ButtonControl control)
		{
			control = null;
			if (keyCode >= KeyCode.Mouse0 && keyCode <= KeyCode.Mouse6)
			{
				control = Mouse.current?.GetButtonControl((int)(keyCode - 323));
				return control != null;
			}
			UnityEngine.InputSystem.Key key;
			switch (keyCode)
			{
			case KeyCode.A:
				key = UnityEngine.InputSystem.Key.A;
				break;
			case KeyCode.B:
				key = UnityEngine.InputSystem.Key.B;
				break;
			case KeyCode.C:
				key = UnityEngine.InputSystem.Key.C;
				break;
			case KeyCode.D:
				key = UnityEngine.InputSystem.Key.D;
				break;
			case KeyCode.E:
				key = UnityEngine.InputSystem.Key.E;
				break;
			case KeyCode.F:
				key = UnityEngine.InputSystem.Key.F;
				break;
			case KeyCode.G:
				key = UnityEngine.InputSystem.Key.G;
				break;
			case KeyCode.H:
				key = UnityEngine.InputSystem.Key.H;
				break;
			case KeyCode.I:
				key = UnityEngine.InputSystem.Key.I;
				break;
			case KeyCode.J:
				key = UnityEngine.InputSystem.Key.J;
				break;
			case KeyCode.K:
				key = UnityEngine.InputSystem.Key.K;
				break;
			case KeyCode.L:
				key = UnityEngine.InputSystem.Key.L;
				break;
			case KeyCode.M:
				key = UnityEngine.InputSystem.Key.M;
				break;
			case KeyCode.N:
				key = UnityEngine.InputSystem.Key.N;
				break;
			case KeyCode.O:
				key = UnityEngine.InputSystem.Key.O;
				break;
			case KeyCode.P:
				key = UnityEngine.InputSystem.Key.P;
				break;
			case KeyCode.Q:
				key = UnityEngine.InputSystem.Key.Q;
				break;
			case KeyCode.R:
				key = UnityEngine.InputSystem.Key.R;
				break;
			case KeyCode.S:
				key = UnityEngine.InputSystem.Key.S;
				break;
			case KeyCode.T:
				key = UnityEngine.InputSystem.Key.T;
				break;
			case KeyCode.U:
				key = UnityEngine.InputSystem.Key.U;
				break;
			case KeyCode.V:
				key = UnityEngine.InputSystem.Key.V;
				break;
			case KeyCode.W:
				key = UnityEngine.InputSystem.Key.W;
				break;
			case KeyCode.X:
				key = UnityEngine.InputSystem.Key.X;
				break;
			case KeyCode.Y:
				key = UnityEngine.InputSystem.Key.Y;
				break;
			case KeyCode.Z:
				key = UnityEngine.InputSystem.Key.Z;
				break;
			case KeyCode.Alpha0:
				key = UnityEngine.InputSystem.Key.Digit0;
				break;
			case KeyCode.Alpha1:
				key = UnityEngine.InputSystem.Key.Digit1;
				break;
			case KeyCode.Alpha2:
				key = UnityEngine.InputSystem.Key.Digit2;
				break;
			case KeyCode.Alpha3:
				key = UnityEngine.InputSystem.Key.Digit3;
				break;
			case KeyCode.Alpha4:
				key = UnityEngine.InputSystem.Key.Digit4;
				break;
			case KeyCode.Alpha5:
				key = UnityEngine.InputSystem.Key.Digit5;
				break;
			case KeyCode.Alpha6:
				key = UnityEngine.InputSystem.Key.Digit6;
				break;
			case KeyCode.Alpha7:
				key = UnityEngine.InputSystem.Key.Digit7;
				break;
			case KeyCode.Alpha8:
				key = UnityEngine.InputSystem.Key.Digit8;
				break;
			case KeyCode.Alpha9:
				key = UnityEngine.InputSystem.Key.Digit9;
				break;
			case KeyCode.LeftShift:
				key = UnityEngine.InputSystem.Key.LeftShift;
				break;
			case KeyCode.RightShift:
				key = UnityEngine.InputSystem.Key.RightShift;
				break;
			case KeyCode.LeftAlt:
				key = UnityEngine.InputSystem.Key.LeftAlt;
				break;
			case KeyCode.RightAlt:
				key = UnityEngine.InputSystem.Key.AltGr;
				break;
			case KeyCode.LeftControl:
				key = UnityEngine.InputSystem.Key.LeftCtrl;
				break;
			case KeyCode.RightControl:
				key = UnityEngine.InputSystem.Key.RightCtrl;
				break;
			case KeyCode.LeftApple:
			case KeyCode.LeftWindows:
				key = UnityEngine.InputSystem.Key.LeftApple;
				break;
			case KeyCode.RightApple:
			case KeyCode.RightWindows:
				key = UnityEngine.InputSystem.Key.RightApple;
				break;
			case KeyCode.Keypad0:
				key = UnityEngine.InputSystem.Key.Numpad0;
				break;
			case KeyCode.Tab:
				key = UnityEngine.InputSystem.Key.Tab;
				break;
			case KeyCode.Return:
				key = UnityEngine.InputSystem.Key.Enter;
				break;
			case KeyCode.Escape:
				key = UnityEngine.InputSystem.Key.Escape;
				break;
			case KeyCode.Space:
				key = UnityEngine.InputSystem.Key.Space;
				break;
			case KeyCode.Backspace:
				key = UnityEngine.InputSystem.Key.Backspace;
				break;
			case KeyCode.Delete:
				key = UnityEngine.InputSystem.Key.Delete;
				break;
			case KeyCode.UpArrow:
				key = UnityEngine.InputSystem.Key.UpArrow;
				break;
			case KeyCode.DownArrow:
				key = UnityEngine.InputSystem.Key.DownArrow;
				break;
			case KeyCode.LeftArrow:
				key = UnityEngine.InputSystem.Key.LeftArrow;
				break;
			case KeyCode.RightArrow:
				key = UnityEngine.InputSystem.Key.RightArrow;
				break;
			case KeyCode.Home:
				key = UnityEngine.InputSystem.Key.Home;
				break;
			case KeyCode.End:
				key = UnityEngine.InputSystem.Key.End;
				break;
			case KeyCode.PageUp:
				key = UnityEngine.InputSystem.Key.PageUp;
				break;
			case KeyCode.PageDown:
				key = UnityEngine.InputSystem.Key.PageDown;
				break;
			case KeyCode.Insert:
				key = UnityEngine.InputSystem.Key.Insert;
				break;
			case KeyCode.KeypadEnter:
				key = UnityEngine.InputSystem.Key.NumpadEnter;
				break;
			case KeyCode.Keypad1:
				key = UnityEngine.InputSystem.Key.Numpad1;
				break;
			case KeyCode.Keypad2:
				key = UnityEngine.InputSystem.Key.Numpad2;
				break;
			case KeyCode.Keypad3:
				key = UnityEngine.InputSystem.Key.Numpad3;
				break;
			case KeyCode.Keypad4:
				key = UnityEngine.InputSystem.Key.Numpad4;
				break;
			case KeyCode.Keypad5:
				key = UnityEngine.InputSystem.Key.Numpad5;
				break;
			case KeyCode.Keypad6:
				key = UnityEngine.InputSystem.Key.Numpad6;
				break;
			case KeyCode.Keypad7:
				key = UnityEngine.InputSystem.Key.Numpad7;
				break;
			case KeyCode.Keypad8:
				key = UnityEngine.InputSystem.Key.Numpad8;
				break;
			case KeyCode.Keypad9:
				key = UnityEngine.InputSystem.Key.Numpad9;
				break;
			case KeyCode.KeypadPlus:
				key = UnityEngine.InputSystem.Key.NumpadPlus;
				break;
			case KeyCode.KeypadMinus:
				key = UnityEngine.InputSystem.Key.NumpadMinus;
				break;
			case KeyCode.KeypadMultiply:
				key = UnityEngine.InputSystem.Key.NumpadMultiply;
				break;
			case KeyCode.KeypadDivide:
				key = UnityEngine.InputSystem.Key.NumpadDivide;
				break;
			case KeyCode.KeypadPeriod:
				key = UnityEngine.InputSystem.Key.NumpadPeriod;
				break;
			case KeyCode.BackQuote:
				key = UnityEngine.InputSystem.Key.Backquote;
				break;
			case KeyCode.Comma:
				key = UnityEngine.InputSystem.Key.Comma;
				break;
			case KeyCode.Period:
				key = UnityEngine.InputSystem.Key.Period;
				break;
			case KeyCode.Slash:
				key = UnityEngine.InputSystem.Key.Slash;
				break;
			case KeyCode.Semicolon:
				key = UnityEngine.InputSystem.Key.Semicolon;
				break;
			case KeyCode.Quote:
				key = UnityEngine.InputSystem.Key.Quote;
				break;
			case KeyCode.Equals:
				key = UnityEngine.InputSystem.Key.Equals;
				break;
			case KeyCode.Minus:
				key = UnityEngine.InputSystem.Key.Minus;
				break;
			case KeyCode.LeftBracket:
				key = UnityEngine.InputSystem.Key.LeftBracket;
				break;
			case KeyCode.RightBracket:
				key = UnityEngine.InputSystem.Key.RightBracket;
				break;
			case KeyCode.Backslash:
				key = UnityEngine.InputSystem.Key.Backslash;
				break;
			case KeyCode.Less:
				key = UnityEngine.InputSystem.Key.OEM1;
				break;
			case KeyCode.Underscore:
				key = UnityEngine.InputSystem.Key.OEM2;
				break;
			case KeyCode.Pipe:
				key = UnityEngine.InputSystem.Key.OEM3;
				break;
			case KeyCode.F1:
				key = UnityEngine.InputSystem.Key.F1;
				break;
			case KeyCode.F2:
				key = UnityEngine.InputSystem.Key.F2;
				break;
			case KeyCode.F3:
				key = UnityEngine.InputSystem.Key.F3;
				break;
			case KeyCode.F4:
				key = UnityEngine.InputSystem.Key.F4;
				break;
			case KeyCode.F5:
				key = UnityEngine.InputSystem.Key.F5;
				break;
			case KeyCode.F6:
				key = UnityEngine.InputSystem.Key.F6;
				break;
			case KeyCode.F7:
				key = UnityEngine.InputSystem.Key.F7;
				break;
			case KeyCode.F8:
				key = UnityEngine.InputSystem.Key.F8;
				break;
			case KeyCode.F9:
				key = UnityEngine.InputSystem.Key.F9;
				break;
			case KeyCode.F10:
				key = UnityEngine.InputSystem.Key.F10;
				break;
			case KeyCode.F11:
				key = UnityEngine.InputSystem.Key.F11;
				break;
			case KeyCode.F12:
				key = UnityEngine.InputSystem.Key.F12;
				break;
			case KeyCode.F13:
				key = UnityEngine.InputSystem.Key.F13;
				break;
			case KeyCode.F14:
				key = UnityEngine.InputSystem.Key.F14;
				break;
			case KeyCode.F15:
				key = UnityEngine.InputSystem.Key.F15;
				break;
			default:
				key = UnityEngine.InputSystem.Key.None;
				break;
			}
			UnityEngine.InputSystem.Key key2 = key;
			if (key2 == UnityEngine.InputSystem.Key.None)
			{
				return false;
			}
			control = Keyboard.current?[key2];
			return control != null;
		}
	}
```


## RwHost / MainActivity presence (strings over dlls/0.0.62)

| DLL | RwHost | MainActivity |
|---|---|---|
| 0Harmony.dll | 0 | 0 |
| AndroidCompat.dll | 0 | 0 |
| Assembly-CSharp.dll | 0 | 0 |
| ModCompatibility.dll | 0 | 0 |
| PortUI.dll | 0 | 0 |
| RimWorld.dll | 0 | 0 |
| UnityStubs.dll | 0 | 0 |
| Waylith.Windowing.dll | 0 | 0 |
| Waylith.dll | 0 | 0 |

## Root cause (v0.0.62)

- `UnityEngine.Input` (UnityStubs.dll) delegates to `InputSystem`/`Mouse.current`;
  `GetMouseButton`/`GetMouseButtonDown`/`GetMouseButtonUp` only flip on the **edge**
  via `InputRuntime.QueueMouseButton` — a held button stays `isPressed == true`
  until a release edge is queued.
- `Waylith.Windowing.WindowInputBridge.OnButton` gates release with `IsGamePointer`:
  when `IsGamePointer` blocks the release, `InputSystem.QueueMouseButton` never sees
  the up-edge, so `Mouse.current.leftButton.isPressed` stays true forever.
