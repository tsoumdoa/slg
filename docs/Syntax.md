# Syntax by example

The text after `//` is the result. Lengths are in a millimeter model.

## Lists

```slg
0..5                  // [0, 1, 2, 3, 4], the end is not included
0..1 by 0.25          // [0, 0.25, 0.5, 0.75]
[0..3, 10]            // [0, 1, 2, 10]
```

```slg
xs = [10, 20, 30, 40]
xs[0]                 // 10
xs[-1]                // 40, counted from the end
xs[1..3]              // [20, 30]
xs[2..]               // [30, 40]
xs[.. by 2]           // [10, 30]
xs[[0, 2]]            // [10, 30]
[..xs, 50]            // [10, 20, 30, 40, 50]
```

Write `[` directly after the name. An index outside the list is an error. A slice stops at the end of the list. On a tree, a slice works per branch. Use `branch` or `item_at` for a single item.

## Conditions

```slg
size = 20
if size < 10 then "S"
else if size < 30 then "M"
else "L"              // "M"
```

```slg
xs = [1, 5, 10]
if xs > 3 then xs else 0          // [0, 5, 10]
xs > 3 and not xs == 10           // [false, true, false]
0 < xs <= 5                       // [true, true, false]
```

With one condition, only the branch that is needed is calculated. With a list of conditions, both are. `if(size < 10, "S", "L")` means the same as the longer form.

## Numbers, units and colors

```slg
3^2                   // 9
-3^2                  // -9
1_000 + 1             // 1001
1km + 1m + 1cm        // 1001010
0.5turn == pi         // true
#ff8800               // a color, also #f80 and #ff880080 with alpha
```

Units are mm, cm, m, km, in, ft, yd, deg, rad, turn, pi and tau.

## Points

```slg
(1m, 0)               // point(1000, 0, 0)
(1m, 0, 2m).z         // 2000
[(0, 0), (1m, 0)]     // two points
```

## Pipes and short functions

A pipe puts its value first. Use `_` to put it somewhere else.

```slg
3 |> pow(2, _)        // 8
[4, 5, 6] |> _[0]     // 4
4 |> [_, _ * 2]       // [4, 8]
```

In a function that works on items, `.z` is short for `p -> p.z`.

```slg
points |> sort_by(.z)
points |> filter(.x > 1m and .x < 3m)
circles |> map(distance(.center, target))
```

## Text

```slg
$"Room {1 + 2}"           // "Room 3"
$"{12.3456:0.00} m2"      // "12.35 m2"
$"{7:000} {{x}}"          // "007 {x}"
$"P{0..3}"                // ["P0", "P1", "P2"]
```

A number without a format has up to six decimals. Keep the text on one line.

## Several names at once

```slg
[low, high] = [2, 5]
[first, _, last] = [1, 2, 3]
zip([1, 2], [3, 4]) |> map((x, y) -> x + y)       // [4, 6]
```

The list needs as many items as there are names. Use `_` to skip one.

## Functions that call themselves

```slg
count_down = n -> if n == 0 then [0] else [n, ..count_down(n - 1)]
count_down(3)         // [3, 2, 1, 0]
```

Each function needs a condition that ends it. Press Esc to stop a script that takes too long. Without that it stops with an error after 100 million steps, which can take several seconds.

## When a calculation fails

```slg
["12", "x"] |> map(t -> try(number(t), -1))       // [12, -1]
```

`try` does not catch a script that exceeds the limits of SLG or that you stop with Esc.

## Inputs with a default

```slg
in { width: Number = 2m, count: Number = 5 }
0..count |> map(i -> (i * width, 0))
```

An input without a wire uses its default. A default is a fixed value, such as a number, text, color, list or point.
