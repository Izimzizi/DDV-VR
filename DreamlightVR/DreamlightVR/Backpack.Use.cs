using System;
using System.Collections.Generic;
using Mdl.Ui;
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
//  - Keep it at your mouth (Gestures) for [UI] BackpackEatHold (the same rising rumble and filling ring as below;
//    move away sooner and nothing happens): food is eaten, an elixir drunk, one per touch (take the hand away from
//    the mouth for the next). Hold the trigger of the hand holding it for [UI] BackpackUseHold (a rumble rising from very
//    mild and a ring filling around the item; let go sooner and nothing happens): a consumable is used, a present
//    opened (an elixir drunk too). Anything refused gives the same "no": two short sharp pulses, the game's own "can't drop" sound,
//    the item shaking before it flies back, and what to do instead on a small panel in your view. While you hold an item that hand's trigger doesn't reach the game.
//  - Split a stack: holding a stack in one hand, grip at it with the other hand and pull apart: the further you pull
//    (up to [UI] BackpackSplitPull), the more the second hand takes (1 up to all but one, a tick on each change).
//    Letting either hand go splits it, as the game's Split does: the part pulled off goes to the first empty slot,
//    the rest back to its own; no empty slot: the "no" and both back.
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
		// a refused use: it shakes in the hand from then
		public float ShakeAt = -10f;
		// the trigger held to use it, since then (-1: not)
		public float ChargeAt = -1f;
		public bool ChargeMouth;
		public MeshRenderer[] Ring;
		// the item's model in T
		public Transform Model;
		// split off the other hand's stack: being pulled apart since SplitFrom (the hands' distance then)
		public Held SplitOf;
		public float SplitFrom;
	}

	private sealed class Flying
	{
		public Transform T;
		public Vector3 From;
		public int Slot;
		public float At;
		// refused: it shakes where it is first, then flies
		public bool Shake;
	}

	private static readonly Held[] held = new Held[2];
	private static readonly bool[] mouthArmed = { true, true };
	// how near the other hand's stack a grip starts a split (real metres)
	private const float SplitReach = 0.12f;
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
				if (Controls.Pressed(h, Btn.Grip) && !StartSplit(h))
				{
					Take(h, now);
				}
				continue;
			}
			Split(h, hd);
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

	// grip at the other hand's stack: a split starts, with one
	private static bool StartSplit(Hand h)
	{
		Held o = held[1 - (int)h];
		if (o?.T == null || o.T.WasCollected || o.Amount < 2 || o.ChargeAt >= 0f)
		{
			return false;
		}
		float s = VRRig.S;
		float d = (HandT(h).position - o.T.position).magnitude;
		if (d > SplitReach * s)
		{
			return false;
		}
		o.OnSlot = false;
		o.Amount -= 1;
		Held hd = new Held { Slot = o.Slot, Id = o.Id, Amount = 1, At = Time.unscaledTime, SplitOf = o };
		hd.SplitFrom = (HandT(h).position - HandT(Other(h)).position).magnitude;
		held[(int)h] = hd;
		HeldModelFrom(hd, o);
		mouthArmed[(int)h] = !Gestures.AtMouth(h);
		Controls.Haptic(h, 0.3f, 0.03f);
		Controls.Haptic(Other(h), 0.3f, 0.03f);
		Plugin.L.LogInfo("Backpack: splitting the stack of slot " + o.Slot + " (" + (o.Amount + 1) + ")");
		return true;
	}

	// a split let go (by hand `by`): the part in hand `part` to the first empty slot, the rest (hand `rest`) back
	private static void FinishSplit(Hand by, Hand part, Hand rest)
	{
		Held p = held[(int)part];
		int e = FirstEmpty(p.Slot);
		string how;
		if (e < 0)
		{
			No(by, "No free slot to split");
			FlyBack(part, true);
			FlyBack(rest, true);
			how = "not split: no empty slot, both back";
		}
		else
		{
			try
			{
				if (MoveInBag(p.Slot, e, p.Amount))
				{
					p.Slot = e;
					how = "split to slot " + e;
					Controls.Haptic(part, 0.3f, 0.03f);
					Controls.Haptic(rest, 0.3f, 0.03f);
				}
				else
				{
					how = "not split (no inventory), both back";
				}
			}
			catch (Exception ex)
			{
				Warn("split", ex);
				how = "the split failed, both back";
			}
			FlyBack(part);
			FlyBack(rest);
		}
		Plugin.L.LogInfo("Backpack: split let go: " + p.Amount + " of item " + p.Id + ": " + how);
	}

	private static Hand Other(Hand h) => h == Hand.Main ? Hand.Off : Hand.Main;

	// while both hands hold the parts: the pull sets this hand's share, the rest stays in the other
	private static void Split(Hand h, Held hd)
	{
		Held o = hd.SplitOf;
		if (o == null)
		{
			return;
		}
		if (held[(int)Other(h)] != o)
		{
			// the other hand let go (or used it): the split is fixed
			hd.SplitOf = null;
			return;
		}
		int total = hd.Amount + o.Amount;
		float s = VRRig.S;
		float pulled = (HandT(h).position - HandT(Other(h)).position).magnitude / s - hd.SplitFrom / s;
		float f = Mathf.Clamp01(pulled / Mathf.Max(0.05f, Plugin.BackpackSplitPull.Value));
		int k = Mathf.Clamp(1 + Mathf.RoundToInt(f * (total - 2)), 1, total - 1);
		if (k != hd.Amount)
		{
			hd.Amount = k;
			o.Amount = total - k;
			Controls.Haptic(h, 0.15f, 0.015f);
		}
	}

	private static void LetGo(Hand h)
	{
		Held hd = held[(int)h];
		Held other = held[(int)Other(h)];
		if (hd.SplitOf != null && other == hd.SplitOf)
		{
			FinishSplit(h, h, Other(h));
			return;
		}
		if (other?.SplitOf == hd)
		{
			FinishSplit(h, Other(h), h);
			return;
		}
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
			No(h, "Take the whole stack");
			FlyBack(h, true);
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
			No(h, NotReady);
			FlyBack(h, true);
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
					No(h, "No free slot to split");
					FlyBack(h, true);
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
			// something that can't be used is refused at once; the rest waits for the hold
			if (CanUse(hd.Slot, false, out string what, out _))
			{
				hd.ChargeAt = Time.unscaledTime;
				hd.ChargeMouth = false;
			}
			else
			{
				Refuse(h, hd, false, what);
			}
			return;
		}
		if (hd.ChargeAt >= 0f)
		{
			Charge(h, hd);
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
		// eating / drinking waits for the hold too (shorter); something you can't eat is refused at once
		if (CanUse(hd.Slot, true, out string why, out _))
		{
			hd.ChargeAt = Time.unscaledTime;
			hd.ChargeMouth = true;
		}
		else
		{
			Refuse(h, hd, true, why);
		}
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
			Refuse(h, hd, mouth, what);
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

	private static void Refuse(Hand h, Held hd, bool mouth, string what)
	{
		string why = what == "the game's inventory isn't loaded" ? NotReady
			: mouth ? (what.StartsWith("consumable") || what.StartsWith("present") ? "Hold trigger to use" : "Can't eat this")
			: what.StartsWith("eat") ? "Eat it instead" : "Can't be used";
		No(h, why);
		hd.ShakeAt = Time.unscaledTime;
		Plugin.L.LogInfo("Backpack: item " + hd.Id + (mouth ? " to the mouth: " : " trigger: ") + what);
	}

	// ---- hold the trigger to use ----

	private const int RingDots = 24;

	// the trigger held on a usable item (or food / an elixir kept at the mouth): a rumble from very mild to strong and
	// a ring filling around the item; used when the hold reaches [UI] BackpackUseHold ([UI] BackpackEatHold at the
	// mouth), nothing if you let go (move away) before
	private static void Charge(Hand h, Held hd)
	{
		bool mouth = hd.ChargeMouth;
		float hold = mouth ? Plugin.BackpackEatHold.Value : Plugin.BackpackUseHold.Value;
		if (mouth ? !Gestures.AtMouth(h) : !Controls.Held(h, Btn.Trigger))
		{
			hd.ChargeAt = -1f;
			Ring(hd, 0f);
			Plugin.L.LogInfo("Backpack: item " + hd.Id + (mouth ? " moved away from the mouth" : " trigger let go") + " before " + hold.ToString("F1") + " s: not used");
			return;
		}
		float p = Mathf.Clamp01((Time.unscaledTime - hd.ChargeAt) / Mathf.Max(0.1f, hold));
		Ring(hd, p);
		if (p < 1f)
		{
			Controls.Haptic(h, Mathf.Lerp(0.04f, 0.7f, p * p), Mathf.Max(0.02f, Time.unscaledDeltaTime * 1.5f));
			return;
		}
		hd.ChargeAt = -1f;
		Ring(hd, 0f);
		Use(h, hd, mouth);
	}

	// the ring around the held item: that part of its dots shown
	private static void Ring(Held hd, float p)
	{
		if (hd.T == null || hd.T.WasCollected)
		{
			return;
		}
		if (hd.Ring == null)
		{
			if (p <= 0f)
			{
				return;
			}
			float size = Plugin.BackpackItemSize.Value;
			hd.Ring = new MeshRenderer[RingDots];
			for (int k = 0; k < RingDots; k++)
			{
				float a = Mathf.PI * 0.5f - k * Mathf.PI * 2f / RingDots;
				Vector3 at = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (size * 0.75f) - Vector3.forward * (size * 0.3f);
				hd.Ring[k] = Quad(hd.T, "RingDot", new Vector2(size * 0.1f, size * 0.1f), new Color(1f, 1f, 1f, 0.9f), at);
			}
		}
		int on = Mathf.FloorToInt(p * RingDots + 0.001f);
		for (int k = 0; k < RingDots; k++)
		{
			if (hd.Ring[k] != null && !hd.Ring[k].WasCollected && hd.Ring[k].gameObject.activeSelf != (k < on))
			{
				hd.Ring[k].gameObject.SetActive(k < on);
			}
		}
	}

	// ---- "no": the same for everything refused ----

	// the second pulse of a "no", per hand (two short sharp pulses; nothing else buzzes like that)
	private static readonly float[] noPulseAt = { -1f, -1f };
	private static Transform noLabel;
	private static TextMeshPro noText;
	private static float noUntil;
	private static bool noSoundLogged;
	private static CloudBack noBack;
	private const float NoPulse = 0.06f, NoGap = 0.08f, NoLabelTime = 2f, ShakeTime = 0.3f;
	private const string NotReady = "Not ready yet";

	// refused: two short pulses, the game's own "can't drop" sound (BackpackContent.failDropOnClickSfx), and what to do
	// instead, on a small panel in your view for a moment (wherever you threw)
	private static void No(Hand h, string why)
	{
		Controls.Haptic(h, 0.8f, NoPulse);
		noPulseAt[(int)h] = Time.unscaledTime + NoPulse + NoGap;
		NoSound();
		NoLabel(h, why);
	}

	private static void NoSound()
	{
		try
		{
			BackpackContent c = Content();
			var e = c?.failDropOnClickSfx;
			if (e == null)
			{
				return;
			}
			GameObject on = Game.LocalPlayer != null && !Game.LocalPlayer.WasCollected ? Game.LocalPlayer.gameObject : c.gameObject;
			e.Post(on);
			if (!noSoundLogged)
			{
				noSoundLogged = true;
				Plugin.L.LogInfo("Backpack: \"no\" sound: the game's BackpackContent.failDropOnClickSfx (" + e.Name + ") on " + on.name);
			}
		}
		catch (Exception ex)
		{
			Warn("no sound", ex);
		}
	}

	private static void NoLabel(Hand h, string why)
	{
		if (noLabel == null || noLabel.WasCollected)
		{
			GameObject g = new GameObject("VR_BackpackNo");
			g.layer = UiPass.Layer;
			noLabel = g.transform;
			noText = Text(noLabel, "", 0.2f, new Vector2(0.4f, 0.08f), Vector3.zero);
			noText.color = Color.white;
			// drawn over everything, after the bag and the slots
			OnTop(noText, 4501);
		}

		bool was = noLabel.gameObject.activeSelf;
		noLabel.gameObject.SetActive(true);
		noText.text = why;
		// the tool cloud behind the whole text (it faces away from you: +z is further), sized to it
		noBack = CoverTexts(noBack, noLabel, 4500, noText);
		if (!was)
		{
			noLabel.position = NoSpot();
		}
		noUntil = Time.unscaledTime + NoLabelTime;
	}

	// each frame (UsePlace): the second pulses, the label facing you and fading
	private static void NoTick()
	{
		float now = Time.unscaledTime;
		for (int i = 0; i < 2; i++)
		{
			if (noPulseAt[i] >= 0f && now >= noPulseAt[i])
			{
				noPulseAt[i] = -1f;
				Controls.Haptic((Hand)i, 0.8f, NoPulse);
			}
		}
		if (noLabel == null || noLabel.WasCollected || !noLabel.gameObject.activeSelf)
		{
			return;
		}
		if (now > noUntil || state == State.Away)
		{
			noLabel.gameObject.SetActive(false);
			return;
		}
		float s = VRRig.S;
		noLabel.localScale = new Vector3(s, s, s);
		// with the bag
		noLabel.position = NoSpot();
		Vector3 look = noLabel.position - VRRig.I.Head.position;
		if (look.sqrMagnitude > 1e-6f)
		{
			noLabel.rotation = Quaternion.LookRotation(look, Vector3.up);
		}
		float a = Mathf.Clamp01((noUntil - now) / 0.4f);
		Color c = noText.color;
		c.a = a;
		noText.color = c;
		FadeCloud(noBack, a);
	}

	// 0.6 m in front of your eyes, a little below the middle of your view
	// where the note comes out of the bag, where the items aren't: in front of the bag body's middle when the items are
	// above it, above the bag's opening when they are in front of it
	private static Vector3 NoSpot()
	{
		float s = VRRig.S;
		Vector3 head = VRRig.I.Head.position;
		if (root == null || root.WasCollected)
		{
			return head + VRRig.I.Head.forward * (0.6f * s);
		}
		Vector3 c = BagCentre();
		if (Plugin.BackpackItemsPlace.Value == "Above")
		{
			Vector3 towards = Vector3.ProjectOnPlane(head - c, Vector3.up);
			towards = towards.sqrMagnitude > 1e-6f ? towards.normalized : -VRRig.I.Head.forward;
			return c + towards * ((BagBounds.extents.z + 0.04f) * s);
		}
		return c + Vector3.up * ((BagBounds.extents.y + 0.08f) * s);
	}

	// a quick side-to-side shake (real metres, along the view's right)
	private static Vector3 Shake(float since)
	{
		if (since < 0f || since > ShakeTime)
		{
			return Vector3.zero;
		}
		float k = 1f - since / ShakeTime;
		return VRRig.I.Head.right * (Mathf.Sin(since * 60f) * 0.012f * k * VRRig.S);
	}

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
			copy.localPosition = sp.InnerPos;
			copy.localRotation = sp.InnerRot;
			copy.localScale = sp.Inner.localScale;
			hd.Model = copy;
		}
		CopyMarkers(sp.T, hd.T);
		float size = Plugin.BackpackItemSize.Value;
		hd.Count = CountBadge(hd.T, size);
		hd.Shown = -1;
		ToPanelLayer(hd.T);
	}

	// a held item's look copied from another held item (a split)
	private static void HeldModelFrom(Held hd, Held from)
	{
		GameObject g = new GameObject("VR_BackpackHeld");
		g.layer = UiPass.Layer;
		hd.T = g.transform;
		if (from.Model != null && !from.Model.WasCollected)
		{
			Transform copy = UnityEngine.Object.Instantiate(from.Model.gameObject).transform;
			copy.SetParent(hd.T, false);
			copy.localPosition = from.Model.localPosition;
			copy.localRotation = from.Model.localRotation;
			copy.localScale = from.Model.localScale;
			hd.Model = copy;
		}
		CopyMarkers(from.T, hd.T);
		hd.T.position = from.T.position;
		hd.T.rotation = from.T.rotation;
		hd.T.localScale = from.T.localScale;
		hd.Count = CountBadge(hd.T, Plugin.BackpackItemSize.Value);
		hd.Shown = -1;
		ToPanelLayer(hd.T);
	}

	// the quest and gift markers go with the item into the hand (copies, where they are on the slot)
	private static void CopyMarkers(Transform from, Transform to)
	{
		for (int i = 0; i < from.childCount; i++)
		{
			Transform c = from.GetChild(i);
			if (c.name != "Marker")
			{
				continue;
			}
			Transform m = UnityEngine.Object.Instantiate(c.gameObject).transform;
			m.name = "Marker";
			m.SetParent(to, false);
			m.localPosition = c.localPosition;
			m.localRotation = c.localRotation;
			m.localScale = c.localScale;
			m.gameObject.SetActive(true);
		}
	}

	// a slot's markers shown while something is left in it
	private static void ShowMarkers(Transform spot, bool on)
	{
		for (int i = 0; i < spot.childCount; i++)
		{
			Transform c = spot.GetChild(i);
			if (c.name == "Marker" && c.gameObject.activeSelf != on)
			{
				c.gameObject.SetActive(on);
			}
		}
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
	private static void FlyBack(Hand h, bool shake = false)
	{
		Held hd = held[(int)h];
		held[(int)h] = null;
		if (hd?.T == null || hd.T.WasCollected)
		{
			return;
		}
		flying.Add(new Flying { T = hd.T, From = hd.T.position, Slot = hd.Slot, At = Time.unscaledTime, Shake = shake });
	}

	// just before drawing: the held items in the hands, the ones flying back, what is left in each slot
	private static void UsePlace()
	{
		NoTick();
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
			hd.T.position = at + Shake(Time.unscaledTime - hd.ShakeAt);
			hd.T.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(at - head, Vector3.up).normalized + Vector3.up * 1e-4f, Vector3.up);
			hd.T.localScale = new Vector3(s, s, s);
			if (hd.Shown != hd.Amount)
			{
				hd.Shown = hd.Amount;
				SetCount(hd.Count, hd.Amount);
			}
		}
		for (int i = flying.Count - 1; i >= 0; i--)
		{
			Flying f = flying[i];
			float since = Time.unscaledTime - f.At;
			if (f.Shake && since < ShakeTime && f.T != null && !f.T.WasCollected)
			{
				f.T.position = f.From + Shake(since);
				continue;
			}
			float t = (since - (f.Shake ? ShakeTime : 0f)) / FlyTime;
			Spot to = spots.Find(sp => sp.Slot.Index == f.Slot);
			// its slot on another page: to that page's button, which pulses as it gets there
			Tab tab = to == null ? PageTabOf(f.Slot) : null;
			Transform dest = to != null ? to.T : tab?.T;
			if (t >= 1f && tab != null)
			{
				tab.FlashAt = Time.unscaledTime;
			}
			if (t >= 1f || dest == null || f.T == null || f.T.WasCollected)
			{
				if (f.T != null && !f.T.WasCollected)
				{
					UnityEngine.Object.Destroy(f.T.gameObject);
				}
				flying.RemoveAt(i);
				continue;
			}
			float e = 1f - (1f - t) * (1f - t);
			f.T.position = Vector3.Lerp(f.From, dest.position, e);
			f.T.localScale = Vector3.one * (s * Mathf.Lerp(1f, to != null ? 0.8f : 0.3f, e));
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
				ShowMarkers(sp.T, left > 0);
			}
			if (sp.Count != null)
			{
				SetCount(sp.Count, left);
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
		if (infoCard != null && !infoCard.WasCollected)
		{
			infoCard.gameObject.SetActive(false);
		}
		infoShown = 0;
		if (noLabel != null && !noLabel.WasCollected)
		{
			noLabel.gameObject.SetActive(false);
		}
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
