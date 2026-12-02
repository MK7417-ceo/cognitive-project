# VR on PC — Quest Link Setup (Cognitive Cricket Project)

How to run the game **inside** the Meta Quest headset from the PC
(Unity Play mode via Quest Link / Air Link).

## Why the headset showed a flat mirror before

The project had **no XR Plug-in Management settings at all**, so Unity
never started an XR display subsystem when you pressed Play. The game
rendered flat on the monitor and the headset could only mirror that flat
view. The one-click menu item below fixes exactly that.

## One-time setup in Unity (do this first)

1. Open the project in Unity **6000.6.7f1** (do NOT click Continue /
   downgrade if Unity asks about another version).
2. Make sure Play mode is **stopped**.
3. Top menu: **Meta Quest → Enable OpenXR for PC VR (Standalone)**.
   It assigns the OpenXR loader for Windows and enables the Oculus Touch
   Controller Profile. A dialog reports what it did.
4. If it reports a failure, do the same by hand:
   Edit → Project Settings → XR Plug-in Management → Standalone tab →
   tick **OpenXR** → open the OpenXR settings → tick
   **Oculus Touch Controller Profile**.

## Every time you play (PC VR)

1. On the PC, open the **Meta Horizon Link** app and sign in
   (download: https://www.meta.com/quest/setup/).
2. Connect the headset:
   - **Cable:** USB-C cable PC ↔ Quest → Allow USB debugging → Enable Link.
   - **Wireless (Air Link):** PC and Quest on the same 5 GHz Wi-Fi →
     headset Settings → System → Quest Link → Air Link ON → select your PC.
3. In the Link app on PC, set **OpenXR Runtime = Active** (Settings →
   General).
4. In Unity, open **SampleScene** and press **Play**.

## How to know VR is really running

Watch the Unity Console. You must see:

```
[MetaQuestVR] VR status: IMMERSIVE VR RUNNING | loader=OpenXR Loader | displayRunning=True | HMD=True | leftController=True | rightController=True
```

If it says **DESKTOP MIRROR ONLY**, the loader step above was skipped —
run the menu item again (Play mode stopped) and check the warning line
under it.

## What to check in the headset

1. You start **inside the pavilion** (dressing room), not on the pitch.
   The Auth panel is in front of you. Point a controller at **Guest**
   and pull the **trigger** to continue — no typing needed.
2. In the lobby, point at **Walk Out: Match vs AI Bowler** and pull the
   trigger. The pavilion disappears and you stand at the batsman spot,
   about 1.2 m in front of the stumps, facing the bowler, eye height
   ~1.65 m (your real height).
3. Look around: turning your head must turn the view (6DoF head
   tracking). Both controllers show a small coloured ball + a thin ray.
4. Hold the **grip** button to grab the bat with your hand. Swing it —
   the bat follows your hand.
5. Press **A** (right controller) to recenter your stance at the crease.
6. Pressing keys 2–9 (camera switch) does nothing in VR on purpose:
   the headset stays on the VR batsman camera. Key 1 returns to it.

## If the PC is too slow for Link (integrated graphics)

This PC has integrated graphics only. Quest Link needs a dedicated GPU
for smooth PC VR, so Link may lag or stutter even when everything above
is correct. The fallback is a **standalone APK**: the game runs on the
headset itself and the PC does no rendering.

- Unity: **Meta Quest → Configure Project for Meta Quest 3 & 3S
  (One-Click)** (sets Android/ARM64/SDK + manifest).
- File → Build Settings → switch platform to **Android** →
  select Run Device → your Quest → **Build And Run**.
- Developer Mode must be ON in the Meta Horizon phone app.
- The APK route is not built in this change; it needs a build from the
  user's Unity on Windows.
