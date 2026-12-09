# Scale service

Stateless. `POST /api/v1/scale/resolve` with a vector page (vector-page v1, from Documents) answers its scale
(scale-resolution v1): `established` with the ratio and metres per point when one scale note and the written
dimensions agree, otherwise `unresolved` with the reason, and a suggested ratio when many dimensions agree on another
scale (never applied, for a person to confirm). Every dimension checked is listed with whether it agrees. Nothing is
stored.

```bash
dotnet run --project services/scale/src/BuildingEngine.Scale     # http://localhost:5105
python3 -c 'import json; print(json.dumps({"page": json.load(open("tests/fixtures/plans/dimensions-1-50.vector.json"))}))' \
  | curl -s -H 'Content-Type: application/json' --data-binary @- http://localhost:5105/api/v1/scale/resolve
dotnet test services/scale/tests/BuildingEngine.Scale.Tests
```

## Parts

Blueprice's `ScaleResolver` (BluepriceAPI, main 68e9b8c) split into parts, each a static class with its own tests in
`tests/BuildingEngine.Scale.Tests/ComponentTests.cs`:

1. `TextLines`: words on one baseline joined into lines; `Words` joins touching pieces (closer than a fifth of the
   letter height) into one word with one box, as PdfPig gives rotated text one letter at a time.
2. `ScaleNotes`: "1:100", "M 1 : 50", "Shkalla 1:200", and "1/100" only after a scale word; only common ratios
   (1, 2, 5, 10, 20, 25, 50, 75, 100, 125, 150, 200, 250, 500, 1000).
3. `DimensionText`: a number as metres; a bare number may be m, cm or mm, a written unit fixes it.
4. `DimensionMatcher`: the nearest parallel line beside the number (within 2.5 letter heights, within the line's
   extent, at least as long as the number), and the ratios its length fits within 1%.
5. `ScaleDecider`:

| Case | Outcome |
| --- | --- |
| No scale note | unresolved |
| Several different notes on the page | unresolved (each drawing needs its own viewport) |
| One note, at least 2 dimensions agree, no other scale favoured by more | **established** |
| One note, at least 10 dimensions (and 10%) favour another scale | unresolved, that scale suggested |
| Otherwise (too few dimensions, or another scale favoured) | unresolved, with counts |

Ratios a power of ten apart (1:50 and 1:5) fit the same numbers read in another unit, so they do not compete.

## Tests on real inputs

`SamplePlanTests` runs the service on the sample plans' vector pages (`tools/step-inputs/record.sh`) and compares
with BluepriceAPI's answer (`*.blueprice.json`, `tools/blueprice-baseline`): same outcome, ratio, notes, issue and
agreeing dimensions. On `dimensions-1-50-rotated.pdf` Blueprice reads no note; this service establishes 1:50.
