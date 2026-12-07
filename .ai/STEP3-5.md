# Step 3.5 — Add the Shared WoW Money Component

## Goal

Provide a reusable Blazor display for signed prices in copper. [Step 3](STEP3.md)

## Deliverables

### Files to Create or Update

1. **`Components/Shared/WowMoney.razor`**
   - Accept a `long Copper` parameter. Convert using 100 copper to one silver and 100 silver to one gold.
   - Render each nonzero denomination in its own span, in gold (`g`), silver (`s`), copper (`c`) order. Separate displayed denominations with a single space. Omit zero denominations and write each displayed number without leading zeros. Render a zero amount as `0c` in a copper span.
   - Show a single leading minus sign immediately before the first displayed denomination for negative values. Handle the full `long` range, including `long.MinValue`.
   - Use tabular figures for the entire amount. Apply `currency-gold`, `currency-silver`, and `currency-copper` to the corresponding denomination spans.
2. **`wwwroot/css/app.css`**
   - Reuse existing style tokens and add any missing currency or numeric classes needed by the component.

## Acceptance Checks

- Verify that `0`, `12,345`, and `-12,345` copper display as `0c`, `1g 23s 45c`, and `-1g 23s 45c`, respectively.
- Verify that `99` and `100` copper display as `99c` and `1s`, and that `9,999` and `10,000` copper display as `99s 99c` and `1g`.
- Verify that `10,001` and `-100` copper display as `1g 1c` and `-1s`, and test both endpoints of the `long` range.
- In a browser, verify tabular figures and denomination colors in the dark theme.
