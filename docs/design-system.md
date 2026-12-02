# Knot — Engineering Design System 1.0

Base: latest parameter groups and grid-array development revision `6ad4e25d9ec4ac8b78572d376f3f10efd79e7b16`. Shared palette follows Most revision `65dec130cc063f17e96aac4caff8ee7547836c6e`. Native controls remain native; the AutoCAD palette action CheckBox workaround and queued commands are unchanged. Modal primary actions retain real Button, Enter/Escape semantics; high-contrast mode retains native colors. Tables share selection, borders and headers, retaining explicit formula/error colors and editing constraints. Parameters available directly from constructor header. No geometry, arrays, formula solver, DWG storage or view generation changes.

Manual acceptance in AutoCAD 2021: dock/undock and restart, switch nodes, open Parameters, edit grouped values and grid-array quantities, check contour/rebar formulas, cancel or apply, inspect tree and project manager; 100/125/150% DPI. CI WinForms smoke is not a real AutoCAD host test.

## Solid CAD Minimal

All 56 classic toolbar icons use filled shapes on a native 16×16 grid, at most two semantic colors, and identical scaled geometry at 32×32. No halo, gradient, outline or small text. Steel blue is geometry, green is insertion/update, amber is editing/weld, red is destructive. One common palette is used for light and dark classic toolbar backgrounds. [Vector contact sheet](toolbar-icons.svg) shows each icon at 16px on both backgrounds and 32px enlarged. WinForms smoke validates actual GDI+ output at both sizes (set KNOT_ICON_PREVIEW to a PNG path to export the rendered contact sheet). Existing v2 CUIx is retained on disk; NAPANELS loads v3 once, which may reset the initial dock positions. Stable macro IDs and commands are unchanged. Real AutoCAD visual acceptance remains manual.
