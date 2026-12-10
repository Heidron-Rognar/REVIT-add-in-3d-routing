# Diagnosing "clicked Front and nothing responds"

A report of *"I clicked Front on the ViewCube and it is unresponsive / I cannot see anything"* has
several very different causes, and they are distinguishable by where the **SmoothRoute overlay
panel** is when it happens. Work down this list in order; each step rules a cause in or out.

The panel is the dark 305 px card on the right of the 3D view with the "3D ROUTING · NEW ROUTE" or
"3D ROUTING · EXISTING SOURCE" title. It is the only thing that tells you the session is alive.

## 1. Is the panel there at all?

| What you see | What it means | Next step |
| --- | --- | --- |
| Panel is **gone**, no error dialog | The session stopped. Most likely the command was cancelled, the active view changed, or the document was closed. | Check *Why would the session exit silently* below. |
| Panel is there, but hovering over the 3D view gives **no cursor leg / no coordinates** | The overlay is not receiving mouse input. | Step 2. |
| Panel is there and the readout **does not update** when you move the mouse | The overlay is alive but starved of its refresh loop. | Step 4. |
| Panel updates, but clicking Front **throws nothing and does nothing** | The overlay is covering the ViewCube too. | Step 3. |

## 2. The overlay is an invisible window over the whole 3D view

`ViewportRouteOverlay` is a transparent WPF window aligned to the Revit view rectangle. While a draft
is active it is **on top of the entire 3D view, including the ViewCube**.

- If the ViewCube is *under* the overlay, clicking Front hits the overlay, not Revit, so **the camera
  never moves**. The plane cannot switch, because nothing happened.
- The supported way to move the camera during a draft is stated on the panel: **hold Space and
  middle-drag to orbit**, Space+Shift to orbit, Space+wheel to zoom. Use that, not the ViewCube.
- Pressing **Esc** cancels the draft and removes the overlay; the ViewCube works normally again.

Tell-tale sign this is the cause: the mouse **cross cursor** stays visible over the ViewCube and the
corner of the ViewCube does not highlight on hover.

## 2b. "It shows in isometric but not in the flat cube view"

That is geometry plus draw order, and both are now handled:

- On a flat face the correct working plane is **edge-on**: a horizontal XY route seen from Front is a
  line, and its grid is one line. Isometric hides this because the plane is oblique to the camera.
- The preview, grid, anchor cross and nearby guides are drawn in DirectContext3D's **transparent
  pass**, so model geometry can no longer hide them. Before that change, a route behind a slab or
  duct was invisible in a level side view even though it existed.
- Before the first click the grid and a bold white **anchor cross** are drawn on the plane that is
  actually face-on to the camera, so the start point is always visible.

If a flat view still shows nothing at all - no grid, no white cross, no coordinates updating - the
overlay is not receiving input; go back to step 2.

## 3. Nothing in the model is visible when a plane faces the camera

A route drawn on **XY** is horizontal. Looked at from a flat **Front** face (XZ plane, camera along
+Y) that route is **edge-on**: it projects to a line or a point, and a horizontal grid seen from the
side is a single line. That is geometry, not a bug.

- Accepting one point and switching to Front keeps the accepted point where it is; the leg from the
  anchor to it is edge-on until you draw the next point **on** the new plane.
- The fix is to look at the HUD: it must read something like `XZ · vertical · Free · Ortho on` and
  `PLACE START POINT · XZ plane` before the first click. If it still names XY, the plane did not
  change (see step 2).
- From a flat face, drawing works: the next click projects onto the plane through the anchor at the
  height of the cursor's screen position. If clicks produce nothing at all, the plane is edge-on to
  the camera — the HUD then shows *"The working plane is edge-on to this view. Switch plane (Tab) or
  hold Space to orbit."*

## 4. Why would the session exit silently?

`ViewportRouteSession.Execute` stops without a dialog in these cases, by design:

- the active view is no longer the original **orthographic 3D** view;
- the document changed, closed, or became read-only / modifiable;
- `Tab` then `Esc`-type requests: the **Cancel** request (Esc on the overlay, or Esc at a pick).

The one case that *should* show an error is an unhandled exception in the session loop; that path
ends with a task dialog titled *SmoothRoute 3D preview*. If you get no dialog and no panel, it is one
of the silent stops, not a crash.

## 5. Is the installed build the one from `main`?

The updater resolves `main` to a commit and installs that exact source. Confirm what you have:

1. Open `%LOCALAPPDATA%\SmoothRoute\Updater\settings.json` and read `LastInstalledCommit`.
2. Compare it with the latest commit on
   [main](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/commits/main).
3. If they differ, the update did not install. Close every Revit session and run
   `%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd` again; it refuses to install while
   Revit is running.

A build from before the ViewCube fix will *never* switch planes on a face click, so check this before
reporting the fix as broken.

## 6. Nothing in the add-in can be verified from CI

CI cannot compile against `RevitAPI.dll`, so a green run proves only that the C# parses and the
Revit-free geometry checks pass. Camera/overlay interaction is host-only. When reporting a failure,
include:

- the exact **HUD plane line** (`XY · horizontal`, `XZ · vertical`, …);
- whether the dark panel was **visible**;
- whether the mouse **cursor changed** over the 3D view;
- whether the ViewCube **highlighted** on hover;
- `LastInstalledCommit` from `settings.json`.

That is enough to tell steps 2, 3 and 5 apart without a repro session.
