# Workshop · A shared cut schedule and rack layout

Build a Grasshopper definition that keeps a numerical cut list and modeled rails in agreement. A Panel holds the clearance and minimum length. Two SLG blocks read those same rules. Changing one value updates both outputs.

The exercise assumes square cuts with a gap at each end. Totals are finished lengths. They exclude saw kerf, waste, stock optimization and connection details.

Open **workshop.gh** from the local Windows package to try the connected definition. To assemble it yourself, follow the steps below.

## Build the definition

1. Place three SLG blocks and a Grasshopper Panel. Put the Panel in multiline mode so it sends the entire [rail module](../examples/workshop/rails.lib.slg) as one text item. Paste the file contents into it.
2. Connect the Panel to **lib** on the second and third blocks. Let them solve once before applying their scripts. SLG can then recognize functions passed as values, such as `filter(fits)`.
3. Paste [01-measure.slg](../examples/workshop/01-measure.slg) into the first block and press **Ctrl+Enter**. This block generates the measurement tree. Leave its **lib** unconnected.
4. Apply [02-schedule.slg](../examples/workshop/02-schedule.slg) to the second block and [03-rack.slg](../examples/workshop/03-rack.slg) to the third. Connect the following wires. Missing-input messages are expected until those wires are in place.

| From | To |
| --- | --- |
| Measure · widths | Schedule · widths and Rack · widths |
| Measure · levels | Rack · levels |
| Module Panel | Schedule · lib and Rack · lib |

Connect both **tags** outputs to separate Panels for comparison. Preview **rails** in Rhino. The two occupied racks start at elevations 0 and 2 m. Their rows are spaced 120 mm apart.

## Read the schedule

Each path represents one bay. The first bay contains openings 1010, 280, 810 and 310 mm wide. Every accepted rail loses 5 mm from each end. The finished length must be at least 300 mm. This makes the 310 mm opening a useful boundary test.

| Path | Finished rails in mm | Count | Total in mm | Skipped indices |
| --- | --- | ---: | ---: | --- |
| {0} | 1000, 800, 300 | 3 | 2100 | 1 |
| {1} | empty | 0 | 0 | empty |
| {2} | 1200, 390 | 2 | 1590 | empty |

The total is **3690 mm**. The **total** and **totals** outputs use model units, so a meter model reports 3.69 for the total. **tags** explicitly converts values to millimeters. **skipped** gives zero-based indices into each original branch. Keep the middle branch empty so the second occupied bay stays at {2}.

## Follow the two overloads

The module defines `cut` once, with a case for a number and another for a line. The schedule passes widths through `map(cut)`. The rack builds lines, applies the same call and measures the resulting geometry. Both callbacks use the private `_gap` binding when the second parameter is omitted.

- `filter(fits)` checks the finished size before making geometry. This avoids trimming a blank too short for the requested gaps.
- `branches(row -> range(len(row)))` numbers accepted parts from zero inside each bay. Empty bays generate no positions.
- `sum(sizes)` preserves bay totals. Only `sum(flatten(sizes))` discards the paths to calculate the overall total.

## Change a rule

Edit `_gap = 5mm` to `_gap = 10mm` in the Panel. The 310 mm opening would now produce a 290 mm rail. Both blocks drop it. Expect counts **2, 0, 2**, skipped indices **1, 3** at {0} and a new total of **3350 mm**.

To override the default for one piece, connect the same Panel to another starter block, let it solve and apply this expression.

```slg
cut(1010mm, 8mm)
  |> label()
```

It returns **994 mm** with either Panel setting. When you override a gap in a production workflow, use that same gap for eligibility, scheduling and geometry.

## Troubleshooting and verification

If **fits** or **cut** appears as an input, check that **lib** receives one multiline text item and reapply the block after the module solves. If you substitute measured trees, keep full paths identical between widths and levels and supply one level per occupied bay.

Run `pwsh -NoProfile -File tools/WorkshopSmoke.ps1` after a Release build with Rhino 8 installed. It checks the numerical schedule in meters, then runs connected SLG components with a test data-access adapter in millimeters. It verifies both clearance settings, labels, paths, rack positions and measured lengths. It does not open Rhino or exercise the live Grasshopper scheduler.
