# Knot — Engineering Design System 1.0

Base: latest parameter groups and grid-array development revision `6ad4e25d9ec4ac8b78572d376f3f10efd79e7b16`. Shared palette follows Most revision `65dec130cc063f17e96aac4caff8ee7547836c6e`. Native controls remain native; the AutoCAD palette action CheckBox workaround and queued commands are unchanged. Modal primary actions retain real Button, Enter/Escape semantics; high-contrast mode retains native colors. Tables share selection, borders and headers, retaining explicit formula/error colors and editing constraints. Parameters available directly from constructor header. No geometry, arrays, formula solver, DWG storage or view generation changes.

Manual acceptance in AutoCAD 2021: dock/undock and restart, switch nodes, open Parameters, edit grouped values and grid-array quantities, check contour/rebar formulas, cancel or apply, inspect tree and project manager; 100/125/150% DPI. CI WinForms smoke is not a real AutoCAD host test.
