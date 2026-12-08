using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace DreamlightVR;

// Taking items out of the backpack with your free hand. The item in your hand is only a reference to its slot and
// an amount: nothing leaves the bag until you do something with it.
//  - Grip with the hand at an item (the controller's grip point, as for grabbing tools): you hold one. Keep the hand
//    there for [UI] BackpackTakeAllHold after the press and you hold the whole stack (a buzz says so); pull away
//    sooner and it stays one. The slot shows what is left in it.
//  - It stays in your hand only while you hold the grip. Let go:
//     - over another slot (yours or the companion's): it moves there (the game's container move; onto a different
//       item they swap, when you hold the whole stack);
//     - with a throw (the hand faster than [UI] BackpackThrowSpeed over the last 0.1 s, away from the bag): it
//       drops on the ground (the game only drops whole slots: part of a stack is first moved to an empty slot,
//       yours or the companion's, then that is dropped; with the bag full it buzzes no and goes back);
//     - anywhere else: it flies back to its slot.
//  - Bring it to your mouth (Gestures): food is eaten, an elixir drunk, one per touch (take the hand away from the
//    mouth for the next). Pull the trigger of the hand holding it: a consumable is used, a present opened (an elixir
//    drunk too). Anything else gives a "no" buzz. While you hold an item that hand's trigger doesn't reach the game.
// The fingertip (FingerPoint) is for the buttons only: page tabs and buying.
internal static partial class Backpack
{
	private sealed class Held
	{
		public int Slot;
		public int Id;
		public int Amount;
		public Transform T;
		public TextMeshPro Count;
		public int Shown;
		// still on the slot it was taken from, within the time that takes the whole stack
		public bool OnSlot;
		public float At;
	}

	private sealed class Flying
	{
		public Transform T;
		public Vector3 From;
		public int Slot;
		public float At;
	}

	private static readonly Held[] held = new Held[2];
	private static readonly bool[] mouthArmed = { true, true };
	private static readonly List<Flying> flying = new List<Flying>();

	// the hand's recent positions in the room (real metres, the play space's frame), for its throw speed
	private static readonly Queue<(float t, Vector3 p)>[] trail = { new Queue<(float, Vector3)>(), new Queue<(float, Vector3)>() };

	// a part of a stack moved to an empty slot, to be dropped once it is there
	private static int dropSlot = -1, dropId, dropAmount;
	private static float dropUntil;

	private const float FlyTime = 0.2f;

	private static bool Free(Hand h) => !(state == State.InHand && h == holder);

	private static Transform HandT(Hand h) => h == Hand.Main ? VRRig.I.MainHand : VRRig.I.OffHand;

	// the slot under that hand's grip point: one you have (yours or the companion's), with or without an item
	private static Spot SpotAtHand(Hand h)
	{
		VRRig rig = VRRig.I;
		if (rig == null || spots.Count == 0)
		{
			return null;
		}
		Vector3 p = HandT(h).position;
		Spot near = null;
		float best = Plugin.BackpackItemSize.Value * VRRig.S;
		foreach (Spot sp in spots)
		{
			if (sp.Slot.Lock != 0 || sp.Slot.Index < 0)
			{
				continue;
			}
			float d = (sp.T.position - p).magnitude;
			if (d < best)
			{
				best = d;
				near = sp;
			}
		}
		return near;
	}

	/// <summary>That hand holds an item from the bag, or is at one: its grip belongs to the bag.</summary>
	private static bool UsesHand(Hand h)
	{
		if (state == State.Away || !Free(h))
		{
			return false;
		}
		if (held[(int)h] != null)
		{
			return true;
		}
		Spot sp = SpotAtHand(h);
		return sp != null && sp.Slot.Id != 0;
	}

	// how many of that slot the hands hold
	private static int HeldFrom(int slot, Hand except = (Hand)(-1))
	{
		int n = 0;
		for (int i = 0; i < 2; i++)
		{
			if (held[i] != null && held[i].Slot == slot && i != (int)except)
			{
				n += held[i].Amount;
			}
		}
		return n;
	}

	// each frame while the bag is out
	private static void UseTick()
	{
		PendingDrop();
		float now = Time.unscaledTime;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			int i = (int)h;
			Trail(h, now);
			Held hd = held[i];
			if (!Free(h))
			{
				if (hd != null)
				{
					FlyBack(h);
				}
				continue;
			}
			if (hd == null)
			{
				if (Controls.Pressed(h, Btn.Grip))
				{
					Take(h, now);
				}
				continue;
			}
			if (!Controls.Held(h, Btn.Grip))
			{
				LetGo(h);
				continue;
			}
			if (hd.OnSlot)
			{
				Spot sp = SpotAtHand(h);
				if (sp == null || sp.Slot.Index != hd.Slot)
				{
					// pulled away in time: one
					hd.OnSlot = false;
				}
				else if (now - hd.At >= Plugin.BackpackTakeAllHold.Value)
				{
					hd.OnSlot = false;
					int all = sp.Slot.Amount - HeldFrom(hd.Slot, h);
					if (all > hd.Amount)
					{
						hd.Amount = all;
						Controls.Haptic(h, 0.5f, 0.06f);
						Plugin.L.LogInfo("Backpack: holding the whole stack (" + all + ") of slot " + hd.Slot);
					}
				}
			}
			Mouth(h, hd);
		}
	}

	private static void Take(Hand h, float now)
	{
		Spot sp = SpotAtHand(h);
		if (sp == null || sp.Slot.Id == 0 || sp.Slot.Amount - HeldFrom(sp.Slot.Index) <= 0)
		{
			return;
		}
		Held hd = new Held { Slot = sp.Slot.Index, Id = sp.Slot.Id, Amount = 1, OnSlot = true, At = now };
		held[(int)h] = hd;
		HeldModel(hd, sp);
		mouthArmed[(int)h] = !Gestures.AtMouth(h);
		Controls.Haptic(h, 0.3f, 0.03f);
		Plugin.L.LogInfo("Backpack: took item " + hd.Id + " from slot " + hd.Slot + " (" + sp.Slot.Amount + " there)");
	}

	private static void LetGo(Hand h)
	{
		Held hd = held[(int)h];
		Vector3 v = HandVelocity(h);
		Vector3 away = HandT(h).position - BagCentre();
		bool outwards = Vector3.Dot(v, away) > 0f;
		float speed = v.magnitude;
		Spot sp = SpotAtHand(h);
		string how;
		if (speed > Plugin.BackpackThrowSpeed.Value && outwards)
		{
			how = Drop(h, hd);
		}
		else if (sp != null && sp.Slot.Index != hd.Slot)
		{
			how = MoveTo(h, hd, sp);
		}
		else
		{
			how = "back to its slot";
			FlyBack(h);
		}
		Plugin.L.LogInfo("Backpack: let go of " + hd.Amount + " x item " + hd.Id + " at " + speed.ToString("F2") + " m/s"
			+ (outwards ? " away from the bag" : " towards the bag") + " (throw at " + Plugin.BackpackThrowSpeed.Value.ToString("F1") + "): " + how);
	}

	private static string MoveTo(Hand h, Held hd, Spot sp)
	{
		SlotPeek from = Peek(hd.Slot);
		bool whole = from.Amount == hd.Amount;
		if (sp.Slot.Id != 0 && sp.Slot.Id != hd.Id && !whole)
		{
			No(h);
			FlyBack(h);
			return "not moved (part of a stack onto a different item), back to its slot";
		}
		try
		{
			if (!MoveInBag(hd.Slot, sp.Slot.Index, hd.Amount))
			{
				FlyBack(h);
				return "not moved (no inventory), back to its slot";
			}
		}
		catch (Exception ex)
		{
			Warn("move", ex);
			FlyBack(h);
			return "the move failed, back to its slot";
		}
		Controls.Haptic(h, 0.3f, 0.03f);
		Release(h);
		return "moved to slot " + sp.Slot.Index + (sp.Companion ? " (companion)" : "");
	}

	private static string Drop(Hand h, Held hd)
	{
		if (Content() == null)
		{
			No(h);
			FlyBack(h);
			return "not dropped (the game's inventory isn't loaded), back to its slot";
		}
		try
		{
			if (Peek(hd.Slot).Amount <= hd.Amount)
			{
				DropStack(hd.Slot);
			}
			else
			{
				int e = FirstEmpty(hd.Slot);
				if (e < 0)
				{
					No(h);
					FlyBack(h);
					return "not dropped: the game only drops whole slots (DropContainerInventoryStack has no amount), and part of a stack needs an empty slot to split into first; the bag is full; back to its slot";
				}
				MoveInBag(hd.Slot, e, hd.Amount);
				dropSlot = e;
				dropId = hd.Id;
				dropAmount = hd.Amount;
				dropUntil = Time.unscaledTime + 3f;
				Plugin.L.LogInfo("Backpack: dropping part of a stack: " + hd.Amount + " moved to slot " + e + " first");
			}
		}
		catch (Exception ex)
		{
			Warn("drop", ex);
			FlyBack(h);
			return "the drop failed, back to its slot";
		}
		Controls.Haptic(h, 0.4f, 0.05f);
		Release(h);
		return "thrown: dropped on the ground";
	}

	// the part of a stack moved to an empty slot is there: drop it
	private static void PendingDrop()
	{
		if (dropSlot < 0)
		{
			return;
		}
		SlotPeek s = Peek(dropSlot);
		if (s.Id == dropId && s.Amount == dropAmount)
		{
			int at = dropSlot;
			dropSlot = -1;
			Plugin.L.LogInfo("Backpack: the split part is in slot " + at + ": dropping it");
			try
			{
				DropStack(at);
			}
			catch (Exception ex)
			{
				Warn("drop", ex);
			}
		}
		else if (Time.unscaledTime > dropUntil)
		{
			Plugin.L.LogInfo("Backpack: the split part never reached slot " + dropSlot + "; not dropped");
			dropSlot = -1;
		}
	}

	// at the mouth (once per touch): eat / drink one; the trigger of the holding hand: use / open one
	private static void Mouth(Hand h, Held hd)
	{
		int i = (int)h;
		if (Controls.Pressed(h, Btn.Trigger))
		{
			Use(h, hd, false);
			return;
		}
		if (!Gestures.AtMouth(h))
		{
			mouthArmed[i] = true;
			return;
		}
		if (!mouthArmed[i])
		{
			return;
		}
		mouthArmed[i] = false;
		Use(h, hd, true);
	}

	private static void Use(Hand h, Held hd, bool mouth)
	{
		bool done;
		string what;
		string how = mouth ? " to the mouth: " : " trigger: ";
		try
		{
			done = UseItem(hd.Slot, mouth, out what);
		}
		catch (Exception ex)
		{
			Warn(mouth ? "mouth" : "use", ex);
			done = false;
			what = "failed";
		}
		if (!done)
		{
			No(h);
			Plugin.L.LogInfo("Backpack: item " + hd.Id + how + what);
			return;
		}
		Controls.Haptic(h, 0.35f, 0.05f);
		hd.Amount--;
		Plugin.L.LogInfo("Backpack: item " + hd.Id + how + what + ", " + hd.Amount + " left in the hand");
		if (hd.Amount <= 0)
		{
			Release(h);
		}
	}

	private static void No(Hand h) => Controls.Haptic(h, 0.6f, 0.15f);

	// ---- the hand's speed ----

	private static void Trail(Hand h, float now)
	{
		Queue<(float t, Vector3 p)> q = trail[(int)h];
		Transform holderT = VRRig.I.Holder;
		Vector3 p = holderT != null ? holderT.InverseTransformPoint(HandT(h).position) : HandT(h).position / VRRig.S;
		q.Enqueue((now, p));
		while (q.Count > 2 && now - q.Peek().t > 0.1f)
		{
			q.Dequeue();
		}
	}

	// real metres per second over the last 0.1 s, in the world's directions
	private static Vector3 HandVelocity(Hand h)
	{
		Queue<(float t, Vector3 p)> q = trail[(int)h];
		if (q.Count < 2)
		{
			return Vector3.zero;
		}
		(float t, Vector3 p) first = q.Peek();
		(float t, Vector3 p) last = default;
		foreach ((float t, Vector3 p) e in q)
		{
			last = e;
		}
		float dt = last.t - first.t;
		if (dt < 1e-3f)
		{
			return Vector3.zero;
		}
		Vector3 local = (last.p - first.p) / dt;
		Transform holderT = VRRig.I.Holder;
		return holderT != null ? holderT.rotation * local : local;
	}

	// ---- what you see ----

	private static void HeldModel(Held hd, Spot sp)
	{
		GameObject g = new GameObject("VR_BackpackHeld");
		g.layer = UiPass.Layer;
		hd.T = g.transform;
		if (sp.Inner != null && !sp.Inner.WasCollected)
		{
			Transform copy = UnityEngine.Object.Instantiate(sp.Inner.gameObject).transform;
			copy.SetParent(hd.T, false);
			copy.localPosition = sp.Inner.localPosition;
			copy.localRotation = sp.Inner.localRotation;
			copy.localScale = sp.Inner.localScale;
		}
		float size = Plugin.BackpackItemSize.Value;
		hd.Count = Text(hd.T, "", 0.12f, new Vector2(size * 1.2f, size * 0.4f), new Vector3(0f, -size * 0.75f, 0f));
		hd.Shown = -1;
	}

	private static void Release(Hand h)
	{
		Held hd = held[(int)h];
		held[(int)h] = null;
		if (hd?.T != null && !hd.T.WasCollected)
		{
			UnityEngine.Object.Destroy(hd.T.gameObject);
		}
	}

	// the held item flies back to its slot
	private static void FlyBack(Hand h)
	{
		Held hd = held[(int)h];
		held[(int)h] = null;
		if (hd?.T == null || hd.T.WasCollected)
		{
			return;
		}
		flying.Add(new Flying { T = hd.T, From = hd.T.position, Slot = hd.Slot, At = Time.unscaledTime });
	}

	// just before drawing: the held items in the hands, the ones flying back, what is left in each slot
	private static void UsePlace()
	{
		VRRig rig = VRRig.I;
		float s = VRRig.S;
		Vector3 head = rig.Head.position;
		foreach (Hand h in new[] { Hand.Main, Hand.Off })
		{
			Held hd = held[(int)h];
			if (hd?.T == null || hd.T.WasCollected)
			{
				continue;
			}
			Transform hand = HandT(h);
			Vector3 at = hand.position + hand.forward * (0.03f * s);
			hd.T.position = at;
			hd.T.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(at - head, Vector3.up).normalized + Vector3.up * 1e-4f, Vector3.up);
			hd.T.localScale = new Vector3(s, s, s);
			if (hd.Shown != hd.Amount)
			{
				hd.Shown = hd.Amount;
				hd.Count.text = hd.Amount > 1 ? hd.Amount.ToString() : "";
			}
		}
		for (int i = flying.Count - 1; i >= 0; i--)
		{
			Flying f = flying[i];
			float t = (Time.unscaledTime - f.At) / FlyTime;
			Spot to = spots.Find(sp => sp.Slot.Index == f.Slot);
			if (t >= 1f || to == null || f.T == null || f.T.WasCollected)
			{
				if (f.T != null && !f.T.WasCollected)
				{
					UnityEngine.Object.Destroy(f.T.gameObject);
				}
				flying.RemoveAt(i);
				continue;
			}
			float e = 1f - (1f - t) * (1f - t);
			f.T.position = Vector3.Lerp(f.From, to.T.position, e);
			f.T.localScale = Vector3.one * (s * Mathf.Lerp(1f, 0.8f, e));
		}
		// a slot shows what is left in it (an item flying back still counts as out until it lands)
		foreach (Spot sp in spots)
		{
			if (sp.Slot.Id == 0)
			{
				continue;
			}
			int out1 = HeldFrom(sp.Slot.Index);
			foreach (Flying f in flying)
			{
				if (f.Slot == sp.Slot.Index)
				{
					out1 = Math.Max(out1, 1);
				}
			}
			int left = sp.Slot.Amount - out1;
			if (sp.Shown == left)
			{
				continue;
			}
			sp.Shown = left;
			if (sp.Inner != null && !sp.Inner.WasCollected)
			{
				sp.Inner.gameObject.SetActive(left > 0);
			}
			if (sp.Count != null)
			{
				sp.Count.text = left > 1 ? left.ToString() : "";
			}
		}
	}

	// after the inventory was read again: a held item whose slot changed is let go of
	private static void CheckHeld()
	{
		for (int i = 0; i < 2; i++)
		{
			Held hd = held[i];
			if (hd == null)
			{
				continue;
			}
			SlotPeek s = Peek(hd.Slot);
			if (s.Id != hd.Id || s.Amount <= 0)
			{
				Plugin.L.LogInfo("Backpack: slot " + hd.Slot + " changed under the held item; let go of it");
				Release((Hand)i);
				continue;
			}
			hd.Amount = Math.Min(hd.Amount, s.Amount);
		}
	}

	// the bag is put away: anything held goes back
	private static void UseClose()
	{
		for (int i = 0; i < 2; i++)
		{
			Release((Hand)i);
		}
		foreach (Flying f in flying)
		{
			if (f.T != null && !f.T.WasCollected)
			{
				UnityEngine.Object.Destroy(f.T.gameObject);
			}
		}
		flying.Clear();
	}

	// a slot's item id and amount (0, 0: empty or no inventory)
	private struct SlotPeek
	{
		public int Id;
		public int Amount;
	}

	private static SlotPeek Peek(int index)
	{
		Meta.ContainerInventory.Types.Slot s = SlotAt(index);
		return s == null || s.Amount <= 0 ? default : new SlotPeek { Id = s.Item.ItemID, Amount = s.Amount };
	}
}
