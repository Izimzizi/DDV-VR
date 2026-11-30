using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Mdl.InputSystem;
using Rewired;
using UnityEngine;

namespace DDVVR;

internal static class RewiredBridge
{
	private class Bind
	{
		public int Element;

		public float Sign = 1f;

		public int Range;

		public bool Axis;
	}

	public const int LX = 0;

	public const int LY = 1;

	public const int RX = 2;

	public const int RY = 3;

	public const int A = 4;

	public const int B = 5;

	public const int X = 7;

	public const int Y = 8;

	public const int LB = 10;

	public const int LT = 11;

	public const int RB = 12;

	public const int RT = 13;

	public const int Back = 14;

	public const int Start = 15;

	public const int L3 = 17;

	public const int R3 = 18;

	public const int DUp = 19;

	public const int DRight = 20;

	public const int DDown = 21;

	public const int DLeft = 22;

	private static readonly int[] hwToPad = new int[21]
	{
		0, 1, 2, 3, 11, 13, 4, 5, 7, 8,
		10, 12, 14, 15, 17, 18, 19, 20, 21, 22,
		16
	};

	private static readonly System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>>> map = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>>>();

	private static readonly System.Collections.Generic.Dictionary<int, string> names = new System.Collections.Generic.Dictionary<int, string>();

	private static readonly System.Collections.Generic.Dictionary<string, int> ids = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);

	private static readonly System.Collections.Generic.Dictionary<int, int> actionCategory = new System.Collections.Generic.Dictionary<int, int>();

	public static bool Ready;

	public static int PlayerId;

	private static bool failed;

	private static float nextTry;

	private static int systemPlayerId = 9999999;

	private static string overridesCfg;

	private static int frame = -1;

	private static readonly System.Collections.Generic.Dictionary<long, float> cur = new System.Collections.Generic.Dictionary<long, float>();

	private static readonly System.Collections.Generic.Dictionary<long, float> prev = new System.Collections.Generic.Dictionary<long, float>();

	private static readonly System.Collections.Generic.Dictionary<int, HashSet<int>> enabledCats = new System.Collections.Generic.Dictionary<int, HashSet<int>>();

	private static readonly System.Collections.Generic.Dictionary<int, int> catFrame = new System.Collections.Generic.Dictionary<int, int>();

	private static uint lastPad;

	private static int pressLogs;

	private static readonly string[] elNames = new string[23]
	{
		"LeftStickX", "LeftStickY", "RightStickX", "RightStickY", "A", "B", "C", "X", "Y", "Z",
		"LB", "LT", "RB", "RT", "Back", "Start", "Guide", "L3", "R3", "DpadUp",
		"DpadRight", "DpadDown", "DpadLeft"
	};

	private static bool statesLogged;

	private static bool statesBad;

	private static readonly System.Collections.Generic.Dictionary<int, bool> gameStates = new System.Collections.Generic.Dictionary<int, bool>();

	private static readonly System.Collections.Generic.Dictionary<long, Player> known = new System.Collections.Generic.Dictionary<long, Player>();

	private static readonly System.Collections.Generic.Dictionary<long, float> last = new System.Collections.Generic.Dictionary<long, float>();

	private static int lastFrame = -1;

	private const float Press = 0.5f;

	private static readonly System.Collections.Generic.Dictionary<long, float> pressStart = new System.Collections.Generic.Dictionary<long, float>();

	private static uint anyPrevButtons;

	private static int anyFrame = -1;

	private static bool anyDown;

	private static int HwToPad(int hw)
	{
		if (hw < 0 || hw >= hwToPad.Length)
		{
			return -1;
		}
		return hwToPad[hw];
	}

	private static string NormName(string s)
	{
		StringBuilder stringBuilder = new StringBuilder();
		string text = s ?? "";
		foreach (char c in text)
		{
			if (char.IsLetterOrDigit(c))
			{
				stringBuilder.Append(char.ToLowerInvariant(c));
			}
		}
		return stringBuilder.ToString();
	}

	public static bool? CategoryOn(string name)
	{
		if (!Ready)
		{
			return null;
		}
		try
		{
			int num = -1;
			foreach (InputMapCategory item in L(ReInput.mapping.MapCategories))
			{
				if (item != null && NormName(item.name) == NormName(name))
				{
					num = item.id;
					break;
				}
			}
			if (num < 0)
			{
				return null;
			}
			Player player = ReInput.players.GetPlayer(PlayerId);
			if (player == null)
			{
				return null;
			}
			if (Cats(player).Contains(num))
			{
				return true;
			}
			if (gameStates.TryGetValue(num, out var value))
			{
				return value;
			}
			Il2CppSystem.Collections.Generic.List<ControllerMap> list = new Il2CppSystem.Collections.Generic.List<ControllerMap>();
			player.controllers.maps.GetAllMaps(list);
			bool flag = statesLogged && !statesBad;
			for (int i = 0; i < list.Count; i++)
			{
				ControllerMap controllerMap = list[i];
				if (controllerMap != null && controllerMap.categoryId == num)
				{
					flag = true;
					if (controllerMap.enabled)
					{
						return true;
					}
				}
			}
			return flag ? new bool?(false) : ((bool?)null);
		}
		catch
		{
			return null;
		}
	}

	private static void PressDiag()
	{
		uint padButtons = VRInput.PadButtons;
		uint num = padButtons & ~lastPad;
		lastPad = padButtons;
		if (num == 0 || pressLogs >= 40 || !Ready)
		{
			return;
		}
		pressLogs++;
		try
		{
			HashSet<int> hashSet = Cats(ReInput.players.GetPlayer(PlayerId));
			StringBuilder stringBuilder = new StringBuilder("VR press");
			for (int i = 0; i < 32; i++)
			{
				if ((num & (uint)(1 << i)) != 0)
				{
					StringBuilder stringBuilder2 = stringBuilder.Append(' ');
					PadControl padControl = (PadControl)i;
					stringBuilder2.Append(padControl.ToString());
				}
			}
			stringBuilder.Append(Game.MenuContext ? " (menu)" : " (walking)").Append(" ->");
			int num2 = 0;
			HashSet<string> hashSet2 = new HashSet<string>();
			foreach (System.Collections.Generic.KeyValuePair<int, System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>>> item in map)
			{
				foreach (System.Collections.Generic.KeyValuePair<int, System.Collections.Generic.List<Bind>> item2 in item.Value)
				{
					foreach (Bind item3 in item2.Value)
					{
						if (Mathf.Abs(BindValue(item3)) < 0.5f)
						{
							continue;
						}
						bool flag = item.Key < 0 || hashSet.Count == 0 || hashSet.Contains(item.Key);
						if (!flag || !hashSet2.Add(item2.Key + "/" + item.Key))
						{
							continue;
						}
						string value = "?";
						try
						{
							InputMapCategory mapCategory = ReInput.mapping.GetMapCategory(item.Key);
							if (mapCategory != null)
							{
								value = mapCategory.name;
							}
						}
						catch
						{
						}
						if (num2++ < 25)
						{
							stringBuilder.Append(' ').Append(Name(item2.Key)).Append('[')
								.Append(value)
								.Append(flag ? "" : " OFF")
								.Append(']');
						}
					}
				}
			}
			if (num2 == 0)
			{
				stringBuilder.Append(" nothing");
			}
			Plugin.L.LogInfo(stringBuilder.ToString());
		}
		catch (System.Exception ex)
		{
			Plugin.L.LogWarning("Press diag: " + ex.Message);
			pressLogs = 99;
		}
	}

	public static void Tick()
	{
		try
		{
			PressDiag();
		}
		catch
		{
		}
		if (Ready || failed || Time.unscaledTime < nextTry)
		{
			if (Ready && overridesCfg != Plugin.ActionOverrides.Value)
			{
				Build();
			}
			return;
		}
		nextTry = Time.unscaledTime + 2f;
		try
		{
			if (!ReInput.isReady)
			{
				return;
			}
		}
		catch
		{
			return;
		}
		Build();
	}

	private static void Build()
	{
		try
		{
			map.Clear();
			names.Clear();
			ids.Clear();
			actionCategory.Clear();
			ReInput.MappingHelper mapping = ReInput.mapping;
			foreach (Rewired.InputAction item in L(mapping.Actions))
			{
				if (item != null)
				{
					names[item.id] = item.name;
					ids[item.name] = item.id;
					actionCategory[item.id] = item.categoryId;
				}
			}
			try
			{
				systemPlayerId = ReInput.players.GetSystemPlayer().id;
			}
			catch
			{
			}
			PlayerId = Plugin.RewiredPlayer.Value;
			try
			{
				Il2CppSystem.Collections.Generic.IList<Player> players = ReInput.players.Players;
				StringBuilder stringBuilder = new StringBuilder("Rewired players:");
				int count = players.Cast<Il2CppSystem.Collections.Generic.ICollection<Player>>().Count;
				for (int i = 0; i < count; i++)
				{
					Player player = players[i];
					if (player != null)
					{
						stringBuilder.Append(' ').Append(player.id).Append('=')
							.Append(player.name);
						if (player.name != null && player.name.ToLowerInvariant().Contains("local"))
						{
							PlayerId = player.id;
						}
					}
				}
				stringBuilder.Append(" -> VR controllers drive player ").Append(PlayerId);
				Plugin.L.LogInfo(stringBuilder.ToString());
			}
			catch (System.Exception ex)
			{
				Plugin.L.LogWarning("Rewired players: " + ex.Message);
			}
			StringBuilder stringBuilder2 = new StringBuilder("Game actions (Rewired) -> gamepad:");
			int num = 0;
			Joystick joystick = null;
			try
			{
				if (ReInput.controllers.joystickCount > 0)
				{
					joystick = ReInput.controllers.Joysticks[0];
				}
			}
			catch
			{
			}
			string[] array = new string[2] { "d74a350e-fe8b-4e9e-bbcd-efff16d34115", "19002688-7406-4f4a-8340-8d25335406c8" };
			string text = null;
			foreach (InputMapCategory item2 in L(mapping.MapCategories))
			{
				if (item2 == null)
				{
					continue;
				}
				System.Collections.Generic.List<InputLayout> list = new System.Collections.Generic.List<InputLayout>();
				foreach (InputLayout item3 in L(mapping.JoystickLayouts))
				{
					if (item3 != null)
					{
						if (item3.name == "Default" || item3.id == 0)
						{
							list.Insert(0, item3);
						}
						else
						{
							list.Add(item3);
						}
					}
				}
				bool flag = false;
				foreach (InputLayout item4 in list)
				{
					if (flag)
					{
						break;
					}
					JoystickMap joystickMap = null;
					if (joystick != null)
					{
						try
						{
							joystickMap = mapping.GetJoystickMapInstance(joystick, item2.id, item4.id);
							if (joystickMap != null)
							{
								text = "pad " + joystick.name;
							}
						}
						catch
						{
						}
					}
					if (joystickMap == null)
					{
						string[] array2 = array;
						foreach (string text2 in array2)
						{
							try
							{
								joystickMap = mapping.GetJoystickMapInstance(new Il2CppSystem.Guid(text2), item2.id, item4.id);
							}
							catch
							{
								joystickMap = null;
							}
							if (joystickMap != null)
							{
								text = "Xbox layout " + text2;
								break;
							}
						}
					}
					if (joystickMap == null)
					{
						continue;
					}
					Il2CppSystem.Collections.Generic.IList<ActionElementMap> allMaps = joystickMap.AllMaps;
					if (allMaps == null)
					{
						continue;
					}
					flag = true;
					bool flag2 = false;
					foreach (ActionElementMap item5 in L(allMaps))
					{
						if (item5 == null || !item5.enabled)
						{
							continue;
						}
						int num2 = HwToPad(item5.elementIdentifierId);
						if (num2 >= 0)
						{
							if (!flag2)
							{
								flag2 = true;
								stringBuilder2.Append("\n  [").Append(item2.name).Append(" / ")
									.Append(item4.name)
									.Append(']');
							}
							Bind bind = new Bind
							{
								Element = num2
							};
							if (item5.elementType == ControllerElementType.Axis)
							{
								bind.Axis = true;
								bind.Range = (int)item5.axisRange;
								bind.Sign = ((item5.axisContribution == Pole.Negative) ? (-1f) : 1f) * (item5.invert ? (-1f) : 1f);
							}
							else
							{
								bind.Sign = ((item5.axisContribution == Pole.Negative) ? (-1f) : 1f);
							}
							Add(item2.id, item5.actionId, bind);
							num++;
							StringBuilder stringBuilder3 = stringBuilder2.Append("\n    ").Append(Name(item5.actionId)).Append(" = ")
								.Append(ElementName(bind.Element));
							string value;
							if (!bind.Axis || bind.Range == 0)
							{
								value = "";
							}
							else
							{
								value = ((bind.Range == 1) ? "+" : "-");
							}
							stringBuilder3.Append(value).Append((bind.Sign < 0f) ? " (inverted)" : "");
						}
					}
				}
			}
			stringBuilder2.Append("\n  (gamepad maps from: ").Append(text ?? "none found").Append(')');
			if (num == 0)
			{
				stringBuilder2.Append("\n  (the game has no gamepad layout - using action names)");
			}
			stringBuilder2.Append("\n  [by name, actions without a gamepad button]");
			Guess(stringBuilder2);
			Overrides(stringBuilder2);
			stringBuilder2.Append("\n  All actions:");
			foreach (System.Collections.Generic.KeyValuePair<int, string> name in names)
			{
				stringBuilder2.Append(' ').Append(name.Value);
			}
			Plugin.L.LogInfo(stringBuilder2.ToString());
			Ready = true;
		}
		catch (System.Exception ex2)
		{
			failed = true;
			Plugin.L.LogError("Rewired setup failed (no VR controls): " + ex2);
		}
	}

	private static System.Collections.Generic.IEnumerable<T> L<T>(Il2CppSystem.Collections.Generic.IList<T> l) where T : Il2CppObjectBase
	{
		if (l != null)
		{
			int n = l.Cast<Il2CppSystem.Collections.Generic.ICollection<T>>().Count;
			for (int i = 0; i < n; i++)
			{
				yield return l[i];
			}
		}
	}

	private static void Add(int cat, int action, Bind b)
	{
		if (!map.TryGetValue(cat, out var value))
		{
			value = (map[cat] = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>>());
		}
		if (!value.TryGetValue(action, out var value2))
		{
			value2 = (value[action] = new System.Collections.Generic.List<Bind>());
		}
		value2.Add(b);
	}

	private static string ElementName(int e)
	{
		if (e < 0 || e >= elNames.Length)
		{
			return "element" + e;
		}
		return elNames[e];
	}

	private static int ElementId(string n)
	{
		for (int i = 0; i < elNames.Length; i++)
		{
			if (string.Equals(elNames[i], n, System.StringComparison.OrdinalIgnoreCase))
			{
				return i;
			}
		}
		switch (n.ToLowerInvariant())
		{
		case "view":
		case "select":
			return 14;
		case "menu":
			return 15;
		case "up":
			return 19;
		case "down":
			return 21;
		case "left":
			return 22;
		case "right":
			return 20;
		default:
			return -1;
		}
	}

	private static void Overrides(StringBuilder sb)
	{
		overridesCfg = Plugin.ActionOverrides.Value ?? "";
		string[] array = overridesCfg.Split(';');
		for (int i = 0; i < array.Length; i++)
		{
			string[] array2 = array[i].Split('=');
			if (array2.Length != 2)
			{
				continue;
			}
			string text = array2[0].Trim();
			string text2 = array2[1].Trim();
			if (!ids.TryGetValue(text, out var value))
			{
				sb.Append("\n  override: unknown action '").Append(text).Append('\'');
				continue;
			}
			float sign = 1f;
			if (text2.StartsWith("-"))
			{
				sign = -1f;
				text2 = text2.Substring(1);
			}
			int num = ElementId(text2);
			if (num < 0)
			{
				sb.Append("\n  override: unknown button '").Append(text2).Append('\'');
				continue;
			}
			foreach (System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>> value2 in map.Values)
			{
				value2.Remove(value);
			}
			Add(-1, value, new Bind
			{
				Element = num,
				Sign = sign,
				Axis = (num <= 3)
			});
			sb.Append("\n  override: ").Append(text).Append(" = ")
				.Append(text2);
		}
	}

	private static void Guess(StringBuilder sb)
	{
		foreach (System.Collections.Generic.KeyValuePair<int, string> name in names)
		{
			bool flag = false;
			foreach (System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>> value in map.Values)
			{
				if (value.ContainsKey(name.Key))
				{
					flag = true;
					break;
				}
			}
			if (flag)
			{
				continue;
			}
			string text = name.Value.ToLowerInvariant().Replace(" ", "").Replace("_", "");
			int num = -1;
			float sign = 1f;
			switch (text)
			{
			case "movex":
			case "horizontal":
			case "uihorizontal":
			case "movehorizontal":
				num = 0;
				break;
			case "movey":
			case "vertical":
			case "uivertical":
			case "movevertical":
				num = 1;
				break;
			case "lookx":
			case "aimx":
				num = 2;
				break;
			case "looky":
			case "aimy":
				num = 3;
				break;
			default:
				{
					if (!text.Contains("fire"))
					{
						switch (text)
						{
						case "attack":
						case "shoot":
							break;
						case "aim":
							goto IL_0193;
						default:
							goto IL_019c;
						}
					}
					num = 13;
					break;
				}
				IL_019c:
				if (text.Contains("jump") || text.Contains("submit") || text == "confirm" || text == "uisubmit")
				{
					num = 4;
					break;
				}
				if (text.Contains("cancel") || text == "back" || text.Contains("crouch"))
				{
					num = 5;
					break;
				}
				if (text.Contains("reload"))
				{
					num = 7;
					break;
				}
				switch (text)
				{
				case "activate":
				case "use":
				case "interact":
					num = 8;
					break;
				default:
					if (text.Contains("grenade") && !text.Contains("next") && !text.Contains("prev"))
					{
						num = 10;
						break;
					}
					if (text.Contains("melee"))
					{
						num = 12;
						break;
					}
					if (text.Contains("run") || text.Contains("sprint"))
					{
						num = 17;
						break;
					}
					if (text.Contains("inventory"))
					{
						num = 14;
						break;
					}
					if (text.Contains("pause") || text == "start" || text.Contains("option"))
					{
						num = 15;
						break;
					}
					switch (text)
					{
					case "nextweapon":
						num = 19;
						break;
					case "prevweapon":
						num = 21;
						break;
					case "nextgrenade":
						num = 20;
						break;
					case "prevgrenade":
						num = 22;
						break;
					}
					break;
				}
				break;
				IL_0193:
				num = 11;
				break;
			}
			if (num >= 0)
			{
				Add(-1, name.Key, new Bind
				{
					Element = num,
					Sign = sign,
					Axis = (num <= 3)
				});
				sb.Append("\n    ").Append(name.Value).Append(" = ")
					.Append(ElementName(num));
			}
		}
	}

	public static string Name(int id)
	{
		if (!names.TryGetValue(id, out var value))
		{
			return "#" + id;
		}
		return value;
	}

	public static int ElementFor(int action, int category, bool negative)
	{
		if (!Ready || action < 0)
		{
			return -1;
		}
		int result = -1;
		int num = -1;
		foreach (System.Collections.Generic.KeyValuePair<int, System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>>> item in map)
		{
			if (!item.Value.TryGetValue(action, out var value))
			{
				continue;
			}
			foreach (Bind item2 in value)
			{
				int num2 = 0;
				if (item.Key == -1)
				{
					num2 += 4;
				}
				if (category >= 0 && item.Key == category)
				{
					num2 += 2;
				}
				bool flag = (item2.Axis ? (item2.Range == 2 != item2.Sign < 0f) : (item2.Sign < 0f));
				if (item2.Axis && item2.Range == 0)
				{
					flag = negative;
				}
				if (flag == negative)
				{
					num2++;
				}
				if (num2 > num)
				{
					num = num2;
					result = item2.Element;
				}
			}
		}
		return result;
	}

	public static System.Collections.Generic.IEnumerable<int> AllActionIds()
	{
		return names.Keys;
	}

	public static int Id(string name)
	{
		if (name == null || !ids.TryGetValue(name, out var value))
		{
			return -1;
		}
		return value;
	}

	private static float Element(int e)
	{
		PadControl padControl;
		switch (e)
		{
		case 0:
			return VRInput.PadLeftStick.x;
		case 1:
			return VRInput.PadLeftStick.y;
		case 2:
			return VRInput.PadRightStick.x;
		case 3:
			return VRInput.PadRightStick.y;
		case 11:
			return VRInput.PadLeftTrigger;
		case 13:
			return VRInput.PadRightTrigger;
		case 4:
			padControl = PadControl.ButtonSouth;
			break;
		case 5:
			padControl = PadControl.ButtonEast;
			break;
		case 7:
			padControl = PadControl.ButtonWest;
			break;
		case 8:
			padControl = PadControl.ButtonNorth;
			break;
		case 10:
			padControl = PadControl.LeftShoulder;
			break;
		case 12:
			padControl = PadControl.RightShoulder;
			break;
		case 14:
			padControl = PadControl.Select;
			break;
		case 15:
			padControl = PadControl.Start;
			break;
		case 17:
			padControl = PadControl.LeftStickButton;
			break;
		case 18:
			padControl = PadControl.RightStickButton;
			break;
		case 19:
			padControl = PadControl.DpadUp;
			break;
		case 21:
			padControl = PadControl.DpadDown;
			break;
		case 22:
			padControl = PadControl.DpadLeft;
			break;
		case 20:
			padControl = PadControl.DpadRight;
			break;
		default:
			return 0f;
		}
		if ((VRInput.PadButtons & (uint)(1 << (int)padControl)) == 0)
		{
			return 0f;
		}
		return 1f;
	}

	private static float BindValue(Bind b)
	{
		float num = Element(b.Element);
		if (b.Range == 1)
		{
			num = Mathf.Max(0f, num);
		}
		else if (b.Range == 2)
		{
			num = Mathf.Max(0f, 0f - num);
		}
		return num * b.Sign;
	}

	private static HashSet<int> Cats(Player p)
	{
		int frameCount = Time.frameCount;
		int id = p.id;
		if (catFrame.TryGetValue(id, out var value) && value == frameCount && enabledCats.TryGetValue(id, out var value2))
		{
			return value2;
		}
		if (!enabledCats.TryGetValue(id, out value2))
		{
			value2 = (enabledCats[id] = new HashSet<int>());
		}
		value2.Clear();
		try
		{
			Il2CppSystem.Collections.Generic.List<ControllerMap> list = new Il2CppSystem.Collections.Generic.List<ControllerMap>();
			p.controllers.maps.GetAllMaps(list);
			for (int i = 0; i < list.Count; i++)
			{
				ControllerMap controllerMap = list[i];
				if (controllerMap != null && controllerMap.enabled)
				{
					value2.Add(controllerMap.categoryId);
				}
			}
		}
		catch
		{
		}
		if (id == PlayerId)
		{
			GameMapStates(value2);
		}
		catFrame[id] = frameCount;
		return value2;
	}

	private static void GameMapStates(HashSet<int> set)
	{
		if (statesBad)
		{
			return;
		}
		try
		{
			RewiredInputProvider instance = RewiredInputProvider.Instance;
			if (instance == null)
			{
				return;
			}
			Il2CppSystem.Collections.Generic.Dictionary<int, RewiredInputProvider.MapState> mapStates = instance.mapStates;
			if (mapStates == null)
			{
				return;
			}
			StringBuilder stringBuilder = (statesLogged ? null : new StringBuilder("Game map switches:"));
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, RewiredInputProvider.MapState> item in mapStates)
			{
				int key = item.Key;
				bool flag = item.Value == RewiredInputProvider.MapState.Enabled;
				if (stringBuilder != null)
				{
					string text = null;
					try
					{
						InputMapCategory mapCategory = ReInput.mapping.GetMapCategory(key);
						if (mapCategory != null)
						{
							text = mapCategory.name;
						}
					}
					catch
					{
					}
					if (text == null)
					{
						stringBuilder.Append(" #").Append(key).Append(flag ? "=on" : "=off")
							.Append(',');
						continue;
					}
					stringBuilder.Append(' ').Append(text).Append(flag ? "=on" : "=off")
						.Append(',');
				}
				if (key >= 0)
				{
					gameStates[key] = flag;
					if (flag)
					{
						set.Add(key);
					}
					else
					{
						set.Remove(key);
					}
				}
			}
			if (stringBuilder != null)
			{
				statesLogged = true;
				Plugin.L.LogInfo(stringBuilder.ToString());
			}
		}
		catch (System.Exception ex)
		{
			statesBad = true;
			Plugin.L.LogWarning("Game map switches unreadable: " + ex.Message);
		}
	}

	private static float Compute(Player p, int action)
	{
		float num = 0f;
		if (map.TryGetValue(-1, out var value) && value.TryGetValue(action, out var value2))
		{
			foreach (Bind item in value2)
			{
				float num2 = BindValue(item);
				if (Mathf.Abs(num2) > Mathf.Abs(num))
				{
					num = num2;
				}
			}
		}
		HashSet<int> hashSet = Cats(p);
		foreach (System.Collections.Generic.KeyValuePair<int, System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Bind>>> item2 in map)
		{
			if (item2.Key < 0 || (hashSet.Count > 0 && !hashSet.Contains(item2.Key)) || !item2.Value.TryGetValue(action, out value2))
			{
				continue;
			}
			foreach (Bind item3 in value2)
			{
				float num3 = BindValue(item3);
				if (Mathf.Abs(num3) > Mathf.Abs(num))
				{
					num = num3;
				}
			}
		}
		return num;
	}

	public static bool Live(Player p)
	{
		if (!Ready || !VRRig.Ready || p == null || VirtualGamepad.Active)
		{
			return false;
		}
		int id;
		try
		{
			id = p.id;
		}
		catch
		{
			return false;
		}
		if (id != PlayerId)
		{
			return id == systemPlayerId;
		}
		return true;
	}

	private static void NewFrame()
	{
		int frameCount = Time.frameCount;
		if (frameCount == frame)
		{
			return;
		}
		frame = frameCount;
		VRInput.EnsureFrame();
		prev.Clear();
		foreach (System.Collections.Generic.KeyValuePair<long, float> item in last)
		{
			prev[item.Key] = item.Value;
		}
		foreach (System.Collections.Generic.KeyValuePair<long, float> item2 in cur)
		{
			prev[item2.Key] = item2.Value;
		}
		cur.Clear();
	}

	public static void EndFrame()
	{
		if (!Ready || Time.frameCount == lastFrame)
		{
			return;
		}
		lastFrame = Time.frameCount;
		if (frame != Time.frameCount)
		{
			VRInput.EnsureFrame();
		}
		last.Clear();
		foreach (System.Collections.Generic.KeyValuePair<long, Player> item in known)
		{
			if (frame == Time.frameCount && cur.TryGetValue(item.Key, out var value))
			{
				last[item.Key] = value;
				continue;
			}
			try
			{
				if (item.Value != null && !item.Value.WasCollected)
				{
					last[item.Key] = Compute(item.Value, (int)(item.Key & 0xFFFFFFFFu));
				}
			}
			catch
			{
			}
		}
	}

	private static float Value(Player p, int action, bool previous)
	{
		NewFrame();
		long key = ((long)p.id << 32) | (uint)action;
		if (!known.ContainsKey(key))
		{
			known[key] = p;
		}
		if (!cur.TryGetValue(key, out var value))
		{
			value = Compute(p, action);
			cur[key] = value;
			if (value > 0.5f)
			{
				if (!pressStart.ContainsKey(key))
				{
					pressStart[key] = Time.unscaledTime;
				}
			}
			else
			{
				pressStart.Remove(key);
			}
		}
		if (!previous)
		{
			return value;
		}
		if (!prev.TryGetValue(key, out var value2))
		{
			return 0f;
		}
		return value2;
	}

	public static float Axis(Player p, int a)
	{
		if (a >= 0)
		{
			return Value(p, a, previous: false);
		}
		return 0f;
	}

	public static float AxisPrev(Player p, int a)
	{
		if (a >= 0)
		{
			return Value(p, a, previous: true);
		}
		return 0f;
	}

	public static bool Button(Player p, int a)
	{
		if (a >= 0)
		{
			return Value(p, a, previous: false) > 0.5f;
		}
		return false;
	}

	public static bool ButtonPrev(Player p, int a)
	{
		if (a >= 0)
		{
			return Value(p, a, previous: true) > 0.5f;
		}
		return false;
	}

	public static bool Down(Player p, int a)
	{
		if (Button(p, a))
		{
			return !ButtonPrev(p, a);
		}
		return false;
	}

	public static bool Up(Player p, int a)
	{
		if (!Button(p, a))
		{
			return ButtonPrev(p, a);
		}
		return false;
	}

	public static bool NegButton(Player p, int a)
	{
		if (a >= 0)
		{
			return Value(p, a, previous: false) < -0.5f;
		}
		return false;
	}

	public static bool NegButtonPrev(Player p, int a)
	{
		if (a >= 0)
		{
			return Value(p, a, previous: true) < -0.5f;
		}
		return false;
	}

	public static bool NegDown(Player p, int a)
	{
		if (NegButton(p, a))
		{
			return !NegButtonPrev(p, a);
		}
		return false;
	}

	public static bool NegUp(Player p, int a)
	{
		if (!NegButton(p, a))
		{
			return NegButtonPrev(p, a);
		}
		return false;
	}

	public static float TimePressed(Player p, int a)
	{
		if (!Button(p, a))
		{
			return 0f;
		}
		long key = ((long)p.id << 32) | (uint)a;
		if (!pressStart.TryGetValue(key, out var value))
		{
			return 0.0001f;
		}
		return Mathf.Max(0.0001f, Time.unscaledTime - value);
	}

	public static bool AnyButton(Player p)
	{
		NewFrame();
		if (VRInput.PadButtons == 0 && !(VRInput.PadLeftTrigger > 0.5f))
		{
			return VRInput.PadRightTrigger > 0.5f;
		}
		return true;
	}

	public static bool AnyButtonDown(Player p)
	{
		NewFrame();
		int frameCount = Time.frameCount;
		if (anyFrame != frameCount)
		{
			anyFrame = frameCount;
			int num = (int)(VRInput.PadButtons | (uint)((VRInput.PadLeftTrigger > 0.5f) ? 1048576 : 0)) | ((VRInput.PadRightTrigger > 0.5f) ? 2097152 : 0);
			anyDown = ((uint)num & ~anyPrevButtons) != 0;
			anyPrevButtons = (uint)num;
		}
		return anyDown;
	}
}
