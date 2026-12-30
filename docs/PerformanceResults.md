# SLG Headless Benchmark Comparison: `5944cff` vs `reviewed`

- **Baseline:** `5944cff` (Slg.Core.dll 195.5 KiB `A43E520C557B` 12/30/2026 14:25:22, Slg.Grasshopper.gha 360.0 KiB `C3FC2D374F36` 12/30/2026 14:25:24)
- **Candidate:** `reviewed` (Slg.Core.dll 268.5 KiB `85F17CA91BED` 12/30/2026 15:06:56, Slg.Grasshopper.gha 378.0 KiB `E89063E6F505` 12/30/2026 15:07:55)
- **Environment:** AMD RYZEN AI MAX+ 395 w/ Radeon 8060S (32 logical cores), .NET 10.0.16, pwsh 7.6.11, `DOTNET_TieredCompilation=0`

## Summary

- Benchmarks compared: **96** timing cases (faster: **86**, slower: **0**, within noise/threshold: **10**; allocation reductions >= 5%: **89**)
- Largest speedups: `helix.run.cached_unchanged_28` (74.68x, -98.66%), `slider.gh.unchanged_heavy_prefix` (71.7x, -98.61%), `slider.gh.changing_heavy_prefix` (71.36x, -98.6%), `trees.simplify_1000` (58.59x, -98.29%), `slider.core.cached_invariant_callback` (52.5x, -98.1%)

## Cache overhead on the candidate

Same binary, same inputs. The ratio divides uncached time by cached time. Below 1 means caching took longer.

| Case | Uncached | Cached | Ratio |
| --- | ---: | ---: | ---: |
| slider.core.unchanged_heavy_prefix | 876.23 us | 45.28 us | 19.35x |
| slider.core.changing_heavy_prefix | 871.52 us | 49.79 us | 17.5x |
| slider.core.changing_list | 24.32 us | 20.46 us | 1.19x |
| slider.core.cheap_slider | 14.83 us | 15.13 us | 0.98x |
| slider.core.varying_callback | 160.43 us | 214.96 us | 0.75x |
| slider.core.invariant_callback | 5.47 ms | 186.45 us | 29.31x |
| helix.run.unchanged_28 | 70.37 us | 1.88 us | 37.47x |
| helix.run.changing_twist_28 | 69.99 us | 70.31 us | 1x |
| helix.run.changing_waist_28 | 68.29 us | 69.48 us | 0.98x |

## Detailed Results

Paired rounds = 3. Timing threshold = 15%. GH solve cases include evaluation and output publication. Unchanged inputs favor reuse.

| Category | Benchmark | 5944cff median | reviewed median | Time Δ | Speedup | 5944cff alloc | reviewed alloc | Alloc Δ | Signal |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| core | `core.library.lookup` | 0.02 us | 0.02 us | 0% | 1x | 0 B | 0 B | 0% | noise |
| core | `core.compile.scalar` | 1.47 us | 0.76 us | -47.92% | 1.92x | 2,568 B | 1,488 B | -42.06% | faster |
| core | `core.compile.face_picker` | 41.96 us | 15.18 us | -63.82% | 2.76x | 60.2 KiB | 18.0 KiB | -70% | faster |
| core | `core.compile.rack_module` | 63.95 us | 21.78 us | -65.94% | 2.94x | 87.6 KiB | 29.3 KiB | -66.55% | faster |
| core | `core.eval.scalar_reused_lib` | 1.59 us | 0.22 us | -86.44% | 7.38x | 6,776 B | 488 B | -92.8% | faster |
| core | `core.eval.scalar_request_lib` | 1.62 us | 0.23 us | -85.97% | 7.13x | 6,776 B | 488 B | -92.8% | faster |
| core | `core.eval.typed_scalar` | 1.79 us | 0.34 us | -80.76% | 5.2x | 7,088 B | 728 B | -89.73% | faster |
| core | `core.eval.typed_list_1000` | 77.35 us | 23.99 us | -68.99% | 3.22x | 77.4 KiB | 32.0 KiB | -58.69% | faster |
| core | `core.eval.untyped_list_1000` | 50.94 us | 4.83 us | -90.52% | 10.55x | 77.1 KiB | 31.7 KiB | -58.83% | faster |
| core | `core.eval.typed_list_10000` | 724.59 us | 221.82 us | -69.39% | 3.27x | 710.2 KiB | 313.2 KiB | -55.9% | faster |
| core | `core.eval.pipeline_map_filter_sort_1000` | 1.08 ms | 384.51 us | -64.38% | 2.81x | 1.49 MiB | 437.6 KiB | -71.31% | faster |
| core | `core.eval.numeric_callbacks_1000` | 1.16 ms | 135.25 us | -88.36% | 8.59x | 1.60 MiB | 250.5 KiB | -84.72% | faster |
| core | `core.eval.fold_scan_pairwise_1000` | 1.53 ms | 245.72 us | -83.9% | 6.21x | 1.87 MiB | 572.2 KiB | -70.12% | faster |
| core | `core.eval.distinct_group_by_1000` | 609.52 us | 198.74 us | -67.39% | 3.07x | 859.8 KiB | 337.1 KiB | -60.79% | faster |
| core | `core.eval.rack_module_200_rails` | 778.57 us | 356.44 us | -54.22% | 2.18x | 937.5 KiB | 381.5 KiB | -59.3% | faster |
| core | `core.input_names.face_picker` | 33.68 us | 35.53 us | +5.49% | 0.95x | 12.4 KiB | 12.4 KiB | -0.44% | noise |
| editor | `editor.analyze_draft.face_picker` | 68.50 us | 28.45 us | -58.46% | 2.41x | 94.8 KiB | 39.9 KiB | -57.92% | faster |
| editor | `editor.analyze_draft.helix` | 80.46 us | 41.64 us | -48.25% | 1.93x | 115.0 KiB | 55.4 KiB | -51.84% | faster |
| editor | `editor.analyze_draft.rack_module` | 114.11 us | 23.04 us | -79.81% | 4.95x | 135.6 KiB | 36.6 KiB | -72.98% | faster |
| editor | `editor.complete.member_face` | 57.81 us | 17.56 us | -69.63% | 3.29x | 75.1 KiB | 20.6 KiB | -72.55% | faster |
| editor | `editor.complete.pipe_face` | 127.97 us | 24.50 us | -80.85% | 5.22x | 172.2 KiB | 34.1 KiB | -80.21% | faster |
| editor | `editor.complete.top_level_helix` | 72.27 us | 23.58 us | -67.37% | 3.06x | 90.7 KiB | 34.2 KiB | -62.3% | faster |
| editor | `editor.complete.module_overload` | 49.70 us | 14.16 us | -71.51% | 3.51x | 51.0 KiB | 21.3 KiB | -58.3% | faster |
| editor | `editor.module_info.build` | 48.60 us | 22.95 us | -52.78% | 2.12x | 67.4 KiB | 28.8 KiB | -57.27% | faster |
| editor | `editor.signature.pipe_move` | 12.03 us | 4.17 us | -65.33% | 2.88x | 15.5 KiB | 7,600 B | -52% | faster |
| editor | `editor.infer_outputs.helix` | 79.36 us | 33.68 us | -57.56% | 2.36x | 105.8 KiB | 44.9 KiB | -57.61% | faster |
| editor | `editor.format.face_picker` | 139.62 us | 42.57 us | -69.51% | 3.28x | 171.3 KiB | 45.8 KiB | -73.27% | faster |
| editor | `editor.format.helix` | 167.99 us | 57.71 us | -65.65% | 2.91x | 233.3 KiB | 66.5 KiB | -71.5% | faster |
| editor | `editor.port_rename.face_picker` | 124.13 us | 73.05 us | -41.15% | 1.7x | 144.1 KiB | 59.1 KiB | -58.98% | faster |
| editor | `editor.wire_hints.chain_3_blocks` | 10.06 us | 4.75 us | -52.74% | 2.12x | 14.9 KiB | 7,464 B | -51.23% | faster |
| gh | `gh.solve.scalar_literal` | 2.94 us | 0.84 us | -71.53% | 3.51x | 8,088 B | 1,640 B | -79.72% | faster |
| gh | `gh.solve.scalar_input` | 3.47 us | 1.31 us | -62.29% | 2.65x | 8,768 B | 2,480 B | -71.72% | faster |
| gh | `gh.solve.list_1000_numbers` | 880.68 us | 59.64 us | -93.23% | 14.77x | 181.0 KiB | 103.9 KiB | -42.57% | faster |
| gh | `gh.solve.list_10000_numbers` | 9.46 ms | 463.28 us | -95.1% | 20.42x | 1.78 MiB | 1018.0 KiB | -44.29% | faster |
| gh | `gh.solve.list_1000_points` | 2.99 ms | 132.05 us | -95.59% | 22.66x | 384.4 KiB | 307.3 KiB | -20.04% | faster |
| gh | `gh.solve.list_500_rects` | 1.87 ms | 102.83 us | -94.51% | 18.22x | 287.2 KiB | 229.6 KiB | -20.06% | faster |
| gh | `gh.solve.tree_100x20_numbers` | 2.19 ms | 205.86 us | -90.6% | 10.64x | 550.4 KiB | 286.2 KiB | -48.01% | faster |
| gh | `gh.solve.tree_1000x1_numbers` | 3.19 ms | 684.48 us | -78.52% | 4.66x | 1.08 MiB | 644.1 KiB | -41.56% | faster |
| gh | `gh.solve.text_to_number_1000` | 892.55 us | 95.04 us | -89.35% | 9.39x | 181.0 KiB | 103.9 KiB | -42.57% | faster |
| gh | `gh.solve.text_preserve_500` | 480.26 us | 436.99 us | -9.01% | 1.1x | 95.8 KiB | 73.6 KiB | -23.21% | noise |
| gh | `gh.memory.unsolved_panel_500` | - | - | - | - | 3,923 B/panel | 4,009 B/panel | +2.19% | flat |
| slider | `slider.core.unchanged_heavy_prefix` | 1.64 ms | 876.23 us | -46.68% | 1.88x | 2.36 MiB | 893.4 KiB | -63.04% | faster |
| slider | `slider.core.changing_heavy_prefix` | 1.65 ms | 871.52 us | -47.08% | 1.89x | 2.36 MiB | 893.4 KiB | -63.04% | faster |
| slider | `slider.core.cached_unchanged_heavy_prefix` | 1.62 ms | 45.28 us | -97.2% | 35.68x | 2.36 MiB | 173.3 KiB | -92.83% | faster |
| slider | `slider.core.cached_changing_heavy_prefix` | 1.60 ms | 49.79 us | -96.88% | 32.06x | 2.36 MiB | 173.3 KiB | -92.83% | faster |
| slider | `slider.core.changing_list` | 156.44 us | 24.32 us | -84.45% | 6.43x | 219.6 KiB | 94.7 KiB | -56.87% | faster |
| slider | `slider.core.cached_changing_list` | 156.82 us | 20.46 us | -86.95% | 7.66x | 219.6 KiB | 94.8 KiB | -56.85% | faster |
| slider | `slider.core.cheap_slider` | 119.88 us | 14.83 us | -87.63% | 8.08x | 148.7 KiB | 63.4 KiB | -57.4% | faster |
| slider | `slider.core.cached_cheap_slider` | 122.49 us | 15.13 us | -87.65% | 8.1x | 148.7 KiB | 63.4 KiB | -57.37% | faster |
| slider | `slider.core.varying_callback` | 583.44 us | 160.43 us | -72.5% | 3.64x | 765.1 KiB | 133.6 KiB | -82.53% | faster |
| slider | `slider.core.cached_varying_callback` | 581.02 us | 214.96 us | -63% | 2.7x | 765.1 KiB | 181.6 KiB | -76.26% | faster |
| slider | `slider.core.invariant_callback` | 9.61 ms | 5.47 ms | -43.11% | 1.76x | 796.3 KiB | 133.6 KiB | -83.22% | faster |
| slider | `slider.core.cached_invariant_callback` | 9.79 ms | 186.45 us | -98.1% | 52.5x | 796.3 KiB | 126.3 KiB | -84.14% | faster |
| slider | `slider.gh.unchanged_helix_profile` | 209.28 us | 85.74 us | -59.03% | 2.44x | 157.0 KiB | 15.2 KiB | -90.33% | faster |
| slider | `slider.gh.changing_twist_helix_profile` | 203.76 us | 136.87 us | -32.83% | 1.49x | 157.1 KiB | 62.5 KiB | -60.22% | faster |
| slider | `slider.gh.unchanged_heavy_prefix` | 4.58 ms | 63.94 us | -98.61% | 71.7x | 2.49 MiB | 237.7 KiB | -90.69% | faster |
| slider | `slider.gh.changing_heavy_prefix` | 4.57 ms | 64.01 us | -98.6% | 71.36x | 2.49 MiB | 237.8 KiB | -90.68% | faster |
| helix | `helix.compile` | 59.70 us | 20.20 us | -66.17% | 2.96x | 82.3 KiB | 27.8 KiB | -66.17% | faster |
| helix | `helix.run.unchanged_28` | 144.60 us | 70.37 us | -51.33% | 2.05x | 186.8 KiB | 62.0 KiB | -66.81% | faster |
| helix | `helix.run.changing_twist_28` | 150.04 us | 69.99 us | -53.35% | 2.14x | 186.8 KiB | 62.0 KiB | -66.8% | faster |
| helix | `helix.run.changing_waist_28` | 142.51 us | 68.29 us | -52.08% | 2.09x | 186.8 KiB | 62.0 KiB | -66.8% | faster |
| helix | `helix.run.changing_layers_8_48` | 137.72 us | 68.25 us | -50.45% | 2.02x | 180.3 KiB | 60.0 KiB | -66.71% | faster |
| helix | `helix.run.high_res_200` | 940.67 us | 472.35 us | -49.79% | 1.99x | 1.18 MiB | 372.4 KiB | -69.1% | faster |
| helix | `helix.run.cached_unchanged_28` | 140.24 us | 1.88 us | -98.66% | 74.68x | 186.8 KiB | 2,352 B | -98.77% | faster |
| helix | `helix.run.cached_changing_twist_28` | 140.22 us | 70.31 us | -49.86% | 1.99x | 186.8 KiB | 61.9 KiB | -66.86% | faster |
| helix | `helix.run.cached_changing_waist_28` | 140.89 us | 69.48 us | -50.69% | 2.03x | 186.8 KiB | 61.9 KiB | -66.86% | faster |
| trees | `trees.branch_lookup_10` | 1.86 us | 0.33 us | -82.25% | 5.63x | 7,024 B | 568 B | -91.91% | faster |
| trees | `trees.branch_lookup_100` | 1.91 us | 0.38 us | -80.2% | 5.05x | 7,024 B | 568 B | -91.91% | faster |
| trees | `trees.branch_lookup_1000` | 1.98 us | 0.35 us | -82.45% | 5.7x | 7,024 B | 568 B | -91.91% | faster |
| trees | `trees.branch_lookup_1000_tail` | 2.22 us | 0.33 us | -85.33% | 6.82x | 7,056 B | 568 B | -91.95% | faster |
| trees | `trees.parent_branch_exact_1000` | 3.49 us | 1.93 us | -44.72% | 1.81x | 15.7 KiB | 9,384 B | -41.76% | noise |
| trees | `trees.parent_branch_ancestor_1000` | 4.17 us | 2.08 us | -50.05% | 2x | 16.0 KiB | 9,448 B | -42.22% | faster |
| trees | `trees.construct_1000x5` | 721.75 us | 44.53 us | -93.83% | 16.21x | 170.5 KiB | 15.8 KiB | -90.72% | faster |
| trees | `trees.to_tree_nested_100x50` | 84.73 us | 44.46 us | -47.53% | 1.91x | 12.9 KiB | 6,000 B | -54.68% | faster |
| trees | `trees.lift_add_500x20` | 779.66 us | 68.39 us | -91.23% | 11.4x | 730.5 KiB | 328.6 KiB | -55.02% | faster |
| trees | `trees.map_branches_500x20` | 4.17 ms | 249.38 us | -94.02% | 16.72x | 5.22 MiB | 558.0 KiB | -89.57% | faster |
| trees | `trees.filter_branches_1000x5` | 1.31 ms | 208.35 us | -84.15% | 6.31x | 1.27 MiB | 331.5 KiB | -74.59% | faster |
| trees | `trees.flatten_500x20` | 177.19 us | 149.58 us | -15.58% | 1.18x | 85.1 KiB | 78.6 KiB | -7.68% | noise |
| trees | `trees.graft_1000` | 768.09 us | 75.17 us | -90.21% | 10.22x | 302.3 KiB | 140.9 KiB | -53.39% | faster |
| trees | `trees.simplify_1000` | 585.53 us | 9.99 us | -98.29% | 58.59x | 155.5 KiB | 48.2 KiB | -69.01% | faster |
| trees | `trees.match_parent_1000_to_100` | 1.93 ms | 253.97 us | -86.81% | 7.58x | 1.50 MiB | 400.0 KiB | -73.89% | faster |
| trees | `trees.zip_500x20` | 701.47 us | 129.53 us | -81.53% | 5.42x | 528.2 KiB | 493.5 KiB | -6.57% | faster |
| geometry | `geometry.points_vectors_500` | 1.30 ms | 619.72 us | -52.47% | 2.1x | 1.48 MiB | 525.9 KiB | -65.27% | faster |
| geometry | `geometry.planes_rotate_move_500` | 566.37 us | 387.92 us | -31.51% | 1.46x | 750.1 KiB | 368.4 KiB | -50.89% | faster |
| geometry | `geometry.analytic_shapes_200` | 712.50 us | 353.66 us | -50.36% | 2.01x | 972.0 KiB | 412.1 KiB | -57.6% | faster |
| geometry | `geometry.point_at_trim_300` | 260.01 us | 97.85 us | -62.37% | 2.66x | 351.3 KiB | 122.0 KiB | -65.26% | faster |
| geometry | `geometry.transform_pts_lines_700` | 473.32 us | 239.84 us | -49.33% | 1.97x | 631.4 KiB | 292.7 KiB | -53.64% | faster |
| geometry | `geometry.explode_box_sort_600_faces` | 436.18 us | 276.72 us | -36.56% | 1.58x | 528.2 KiB | 294.7 KiB | -44.19% | faster |
| geometry | `geometry.bounds_all_1000_points` | 93.04 us | 65.78 us | -29.3% | 1.41x | 499.0 KiB | 808 B | -99.84% | faster |
| geometry | `geometry.bounds_all_200_boxes` | 64.51 us | 51.12 us | -20.76% | 1.26x | 138.1 KiB | 808 B | -99.43% | faster |
| geometry | `geometry.closest_point_500` | 283.08 us | 135.00 us | -52.31% | 2.1x | 415.9 KiB | 168.0 KiB | -59.6% | faster |
| geometry | `geometry.preview_wireframe_helix` | 114.98 us | 22.17 us | -80.72% | 5.19x | 140.7 KiB | 72.0 KiB | -48.86% | faster |
| offscreen_canvas | `canvas.paint_small_25pct` | 13.90 us | 13.99 us | +0.65% | 0.99x | 32 B | 32 B | 0% | noise |
| offscreen_canvas | `canvas.paint_small_100pct` | 74.94 us | 76.01 us | +1.43% | 0.99x | 112 B | 112 B | 0% | noise |
| offscreen_canvas | `canvas.paint_face_picker_25pct` | 28.25 us | 27.85 us | -1.41% | 1.01x | 32 B | 32 B | 0% | noise |
| offscreen_canvas | `canvas.paint_face_picker_100pct` | 342.90 us | 349.63 us | +1.96% | 0.98x | 112 B | 112 B | 0% | noise |
| offscreen_canvas | `canvas.paint_100_small_25pct` | 1.42 ms | 1.43 ms | +1.15% | 0.99x | 3,200 B | 3,200 B | 0% | noise |
