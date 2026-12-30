# SLG Headless Benchmark Comparison: `5944cff` vs `current`

- **Baseline:** `5944cff` (Slg.Core.dll 195.5 KiB `A43E520C557B` 12/30/2026 14:25:22, Slg.Grasshopper.gha 360.0 KiB `C3FC2D374F36` 12/30/2026 14:25:24)
- **Candidate:** `current` (Slg.Core.dll 267.0 KiB `CD99F13E3468` 12/30/2026 14:55:37, Slg.Grasshopper.gha 377.5 KiB `FE773DBE0CD0` 12/30/2026 14:55:38)
- **Environment:** AMD RYZEN AI MAX+ 395 w/ Radeon 8060S (32 logical cores), .NET 10.0.16, pwsh 7.6.11, `DOTNET_TieredCompilation=0`

## Summary

- Benchmarks compared: **88** timing cases (faster: **80**, slower: **0**, within noise/threshold: **8**; allocation reductions >= 5%: **81**)
- Largest speedups: `slider.core.cached_unchanged_heavy_prefix` (101.56x, -99.02%), `slider.gh.unchanged_heavy_prefix` (99.58x, -99%), `helix.run.cached_unchanged_28` (77.2x, -98.7%), `trees.simplify_1000` (60.96x, -98.36%), `slider.gh.changing_heavy_prefix` (42.17x, -97.63%)

## Detailed Results

| Category | Benchmark | 5944cff median | current median | Time Δ | Speedup | 5944cff alloc | current alloc | Alloc Δ | Signal |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| core | `core.library.lookup` | 0.02 us | 0.02 us | 0% | 1x | 0 B | 0 B | 0% | noise |
| core | `core.compile.scalar` | 1.52 us | 0.91 us | -40.24% | 1.67x | 2,568 B | 1,488 B | -42.06% | faster |
| core | `core.compile.face_picker` | 40.62 us | 15.37 us | -62.16% | 2.64x | 60.2 KiB | 18.0 KiB | -70% | faster |
| core | `core.compile.rack_module` | 58.17 us | 22.26 us | -61.74% | 2.61x | 87.6 KiB | 29.3 KiB | -66.55% | faster |
| core | `core.eval.scalar_reused_lib` | 1.72 us | 0.24 us | -86.15% | 7.22x | 6,776 B | 480 B | -92.92% | faster |
| core | `core.eval.scalar_request_lib` | 1.42 us | 0.22 us | -84.17% | 6.32x | 6,776 B | 480 B | -92.92% | faster |
| core | `core.eval.typed_scalar` | 1.69 us | 0.34 us | -79.89% | 4.97x | 7,088 B | 720 B | -89.84% | faster |
| core | `core.eval.typed_list_1000` | 68.41 us | 22.17 us | -67.6% | 3.09x | 77.4 KiB | 32.0 KiB | -58.7% | noise |
| core | `core.eval.untyped_list_1000` | 49.49 us | 4.87 us | -90.16% | 10.16x | 77.1 KiB | 31.7 KiB | -58.84% | faster |
| core | `core.eval.typed_list_10000` | 684.84 us | 215.80 us | -68.49% | 3.17x | 710.2 KiB | 313.2 KiB | -55.9% | faster |
| core | `core.eval.pipeline_map_filter_sort_1000` | 1.05 ms | 373.60 us | -64.42% | 2.81x | 1.49 MiB | 437.6 KiB | -71.31% | faster |
| core | `core.eval.numeric_callbacks_1000` | 1.11 ms | 126.89 us | -88.56% | 8.74x | 1.54 MiB | 250.5 KiB | -84.12% | faster |
| core | `core.eval.fold_scan_pairwise_1000` | 1.31 ms | 273.15 us | -79.21% | 4.81x | 1.69 MiB | 572.2 KiB | -66.87% | faster |
| core | `core.eval.distinct_group_by_1000` | 609.84 us | 193.43 us | -68.28% | 3.15x | 859.8 KiB | 337.1 KiB | -60.79% | faster |
| core | `core.eval.rack_module_200_rails` | 815.20 us | 367.17 us | -54.96% | 2.22x | 961.2 KiB | 381.5 KiB | -60.3% | faster |
| core | `core.input_names.face_picker` | 34.28 us | 33.84 us | -1.28% | 1.01x | 12.6 KiB | 12.8 KiB | +0.86% | noise |
| editor | `editor.analyze_draft.face_picker` | 72.05 us | 32.08 us | -55.47% | 2.25x | 94.8 KiB | 39.8 KiB | -58.05% | faster |
| editor | `editor.analyze_draft.helix` | 84.97 us | 57.56 us | -32.26% | 1.48x | 115.5 KiB | 56.1 KiB | -51.48% | faster |
| editor | `editor.analyze_draft.rack_module` | 107.13 us | 28.94 us | -72.98% | 3.7x | 136.1 KiB | 36.9 KiB | -72.9% | faster |
| editor | `editor.complete.member_face` | 57.62 us | 28.17 us | -51.11% | 2.05x | 75.1 KiB | 20.6 KiB | -72.55% | faster |
| editor | `editor.complete.pipe_face` | 132.53 us | 28.36 us | -78.6% | 4.67x | 172.2 KiB | 34.1 KiB | -80.21% | faster |
| editor | `editor.complete.top_level_helix` | 74.90 us | 28.16 us | -62.41% | 2.66x | 90.7 KiB | 34.2 KiB | -62.3% | faster |
| editor | `editor.complete.module_overload` | 46.23 us | 14.57 us | -68.47% | 3.17x | 51.0 KiB | 21.3 KiB | -58.3% | faster |
| editor | `editor.module_info.build` | 47.49 us | 24.21 us | -49.02% | 1.96x | 67.7 KiB | 28.8 KiB | -57.49% | faster |
| editor | `editor.signature.pipe_move` | 11.49 us | 5.24 us | -54.4% | 2.19x | 15.5 KiB | 7,600 B | -52% | faster |
| editor | `editor.infer_outputs.helix` | 78.03 us | 35.39 us | -54.65% | 2.21x | 106.4 KiB | 45.6 KiB | -57.18% | faster |
| editor | `editor.format.face_picker` | 131.70 us | 48.13 us | -63.45% | 2.74x | 171.3 KiB | 45.8 KiB | -73.27% | faster |
| editor | `editor.format.helix` | 189.30 us | 65.53 us | -65.38% | 2.89x | 233.3 KiB | 66.5 KiB | -71.5% | faster |
| editor | `editor.port_rename.face_picker` | 134.91 us | 104.83 us | -22.29% | 1.29x | 144.5 KiB | 59.5 KiB | -58.84% | faster |
| editor | `editor.wire_hints.chain_3_blocks` | 10.20 us | 5.43 us | -46.78% | 1.88x | 14.9 KiB | 7,464 B | -51.23% | faster |
| gh | `gh.solve.scalar_literal` | 2.73 us | 1.38 us | -49.38% | 1.98x | 8,088 B | 1,632 B | -79.82% | faster |
| gh | `gh.solve.scalar_input` | 3.57 us | 1.32 us | -63.04% | 2.71x | 8,768 B | 2,472 B | -71.81% | faster |
| gh | `gh.solve.list_1000_numbers` | 874.45 us | 36.89 us | -95.78% | 23.7x | 181.0 KiB | 80.5 KiB | -55.53% | faster |
| gh | `gh.solve.list_10000_numbers` | 9.30 ms | 347.88 us | -96.26% | 26.72x | 1.78 MiB | 783.6 KiB | -57.12% | faster |
| gh | `gh.solve.list_1000_points` | 2.96 ms | 71.83 us | -97.57% | 41.19x | 384.4 KiB | 119.5 KiB | -68.9% | faster |
| gh | `gh.solve.list_500_rects` | 1.88 ms | 77.65 us | -95.88% | 24.25x | 287.2 KiB | 151.2 KiB | -47.35% | faster |
| gh | `gh.solve.tree_100x20_numbers` | 2.32 ms | 192.49 us | -91.69% | 12.03x | 550.4 KiB | 286.2 KiB | -48.01% | faster |
| gh | `gh.solve.tree_1000x1_numbers` | 3.26 ms | 806.46 us | -75.29% | 4.05x | 1.08 MiB | 644.1 KiB | -41.56% | faster |
| gh | `gh.solve.text_to_number_1000` | 907.59 us | 106.08 us | -88.31% | 8.56x | 181.0 KiB | 80.5 KiB | -55.53% | faster |
| gh | `gh.solve.text_preserve_500` | 511.93 us | 432.74 us | -15.47% | 1.18x | 95.8 KiB | 29.7 KiB | -69.01% | faster |
| gh | `gh.memory.unsolved_panel_500` | - | - | - | - | 3,924 B/panel | 4,009 B/panel | +2.17% | flat |
| slider | `slider.core.unchanged_heavy_prefix` | 1.75 ms | 946.62 us | -45.81% | 1.85x | 2.30 MiB | 893.3 KiB | -62.06% | faster |
| slider | `slider.core.changing_heavy_prefix` | 1.70 ms | 935.68 us | -44.85% | 1.81x | 2.30 MiB | 893.4 KiB | -62.06% | faster |
| slider | `slider.core.cached_unchanged_heavy_prefix` | 1.56 ms | 15.39 us | -99.02% | 101.56x | 2.30 MiB | 16.7 KiB | -99.29% | faster |
| slider | `slider.core.cached_changing_heavy_prefix` | 1.60 ms | 97.82 us | -93.9% | 16.39x | 2.30 MiB | 189.1 KiB | -91.97% | faster |
| slider | `slider.gh.unchanged_helix_profile` | 194.93 us | 87.31 us | -55.21% | 2.23x | 157.1 KiB | 15.2 KiB | -90.34% | faster |
| slider | `slider.gh.changing_twist_helix_profile` | 193.00 us | 131.53 us | -31.85% | 1.47x | 157.1 KiB | 62.5 KiB | -60.24% | faster |
| slider | `slider.gh.unchanged_heavy_prefix` | 4.44 ms | 44.58 us | -99% | 99.58x | 2.43 MiB | 81.2 KiB | -96.74% | faster |
| slider | `slider.gh.changing_heavy_prefix` | 4.88 ms | 115.85 us | -97.63% | 42.17x | 2.43 MiB | 253.6 KiB | -89.82% | faster |
| helix | `helix.compile` | 56.59 us | 20.93 us | -63.01% | 2.7x | 82.3 KiB | 27.8 KiB | -66.17% | faster |
| helix | `helix.run.unchanged_28` | 154.22 us | 69.68 us | -54.82% | 2.21x | 192.2 KiB | 62.0 KiB | -67.74% | faster |
| helix | `helix.run.changing_twist_28` | 146.07 us | 70.73 us | -51.57% | 2.07x | 192.2 KiB | 62.0 KiB | -67.74% | faster |
| helix | `helix.run.changing_waist_28` | 159.89 us | 69.84 us | -56.32% | 2.29x | 192.2 KiB | 62.0 KiB | -67.74% | faster |
| helix | `helix.run.changing_layers_8_48` | 144.23 us | 70.07 us | -51.42% | 2.06x | 185.5 KiB | 60.0 KiB | -67.64% | faster |
| helix | `helix.run.high_res_200` | 1.01 ms | 477.15 us | -52.86% | 2.12x | 1.21 MiB | 372.4 KiB | -70.04% | faster |
| helix | `helix.run.cached_unchanged_28` | 146.30 us | 1.90 us | -98.7% | 77.2x | 192.2 KiB | 2,344 B | -98.81% | faster |
| helix | `helix.run.cached_changing_twist_28` | 145.97 us | 76.42 us | -47.65% | 1.91x | 192.2 KiB | 61.9 KiB | -67.79% | faster |
| helix | `helix.run.cached_changing_waist_28` | 145.18 us | 70.20 us | -51.65% | 2.07x | 192.2 KiB | 61.9 KiB | -67.79% | faster |
| trees | `trees.branch_lookup_10` | 2.16 us | 0.34 us | -84.24% | 6.35x | 7,024 B | 560 B | -92.03% | faster |
| trees | `trees.branch_lookup_100` | 1.94 us | 0.36 us | -81.61% | 5.44x | 7,024 B | 560 B | -92.03% | faster |
| trees | `trees.branch_lookup_1000` | 2.23 us | 0.32 us | -85.77% | 7.03x | 7,024 B | 560 B | -92.03% | faster |
| trees | `trees.branch_lookup_1000_tail` | 2.60 us | 0.32 us | -87.66% | 8.1x | 7,056 B | 560 B | -92.06% | faster |
| trees | `trees.parent_branch_exact_1000` | 4.12 us | 1.91 us | -53.69% | 2.16x | 15.7 KiB | 9,376 B | -41.81% | faster |
| trees | `trees.parent_branch_ancestor_1000` | 4.97 us | 2.38 us | -52.24% | 2.09x | 16.0 KiB | 9,440 B | -42.27% | faster |
| trees | `trees.construct_1000x5` | 714.83 us | 43.63 us | -93.9% | 16.38x | 170.5 KiB | 15.8 KiB | -90.72% | faster |
| trees | `trees.to_tree_nested_100x50` | 81.37 us | 41.72 us | -48.73% | 1.95x | 12.9 KiB | 6,000 B | -54.68% | faster |
| trees | `trees.lift_add_500x20` | 860.71 us | 94.08 us | -89.07% | 9.15x | 730.5 KiB | 328.6 KiB | -55.02% | faster |
| trees | `trees.map_branches_500x20` | 4.86 ms | 252.98 us | -94.8% | 19.23x | 5.19 MiB | 558.0 KiB | -89.5% | faster |
| trees | `trees.filter_branches_1000x5` | 1.43 ms | 254.03 us | -82.27% | 5.64x | 1.21 MiB | 331.5 KiB | -73.31% | faster |
| trees | `trees.flatten_500x20` | 173.59 us | 138.67 us | -20.12% | 1.25x | 85.1 KiB | 78.6 KiB | -7.69% | faster |
| trees | `trees.graft_1000` | 788.17 us | 68.11 us | -91.36% | 11.57x | 302.3 KiB | 140.9 KiB | -53.39% | faster |
| trees | `trees.simplify_1000` | 605.96 us | 9.94 us | -98.36% | 60.96x | 155.5 KiB | 48.2 KiB | -69.02% | faster |
| trees | `trees.match_parent_1000_to_100` | 1.90 ms | 290.81 us | -84.67% | 6.53x | 1.50 MiB | 400.0 KiB | -73.89% | faster |
| trees | `trees.zip_500x20` | 717.35 us | 71.72 us | -90% | 10x | 528.2 KiB | 493.5 KiB | -6.57% | faster |
| geometry | `geometry.points_vectors_500` | 1.10 ms | 612.42 us | -44.13% | 1.79x | 1.48 MiB | 525.9 KiB | -65.27% | faster |
| geometry | `geometry.planes_rotate_move_500` | 501.63 us | 341.26 us | -31.97% | 1.47x | 750.1 KiB | 368.4 KiB | -50.89% | faster |
| geometry | `geometry.analytic_shapes_200` | 691.82 us | 345.14 us | -50.11% | 2x | 984.5 KiB | 412.1 KiB | -58.14% | faster |
| geometry | `geometry.point_at_trim_300` | 260.59 us | 93.19 us | -64.24% | 2.8x | 351.2 KiB | 122.0 KiB | -65.26% | faster |
| geometry | `geometry.transform_pts_lines_700` | 436.30 us | 253.22 us | -41.96% | 1.72x | 631.4 KiB | 292.7 KiB | -53.64% | faster |
| geometry | `geometry.explode_box_sort_600_faces` | 437.49 us | 273.24 us | -37.54% | 1.6x | 528.2 KiB | 294.7 KiB | -44.2% | faster |
| geometry | `geometry.bounds_all_1000_points` | 84.68 us | 61.92 us | -26.88% | 1.37x | 499.0 KiB | 800 B | -99.84% | faster |
| geometry | `geometry.bounds_all_200_boxes` | 62.06 us | 50.88 us | -18.01% | 1.22x | 138.1 KiB | 800 B | -99.43% | faster |
| geometry | `geometry.closest_point_500` | 330.41 us | 133.61 us | -59.56% | 2.47x | 447.2 KiB | 168.0 KiB | -62.42% | faster |
| geometry | `geometry.preview_wireframe_helix` | 115.14 us | 19.93 us | -82.69% | 5.78x | 140.7 KiB | 72.0 KiB | -48.86% | faster |
| offscreen_canvas | `canvas.paint_small_25pct` | 14.06 us | 13.88 us | -1.31% | 1.01x | 32 B | 32 B | 0% | noise |
| offscreen_canvas | `canvas.paint_small_100pct` | 76.12 us | 74.48 us | -2.15% | 1.02x | 112 B | 112 B | 0% | noise |
| offscreen_canvas | `canvas.paint_face_picker_25pct` | 27.77 us | 28.15 us | +1.38% | 0.99x | 32 B | 32 B | 0% | noise |
| offscreen_canvas | `canvas.paint_face_picker_100pct` | 344.94 us | 344.86 us | -0.02% | 1x | 112 B | 112 B | 0% | noise |
| offscreen_canvas | `canvas.paint_100_small_25pct` | 1.42 ms | 1.42 ms | +0.06% | 1x | 3,200 B | 3,200 B | 0% | noise |
