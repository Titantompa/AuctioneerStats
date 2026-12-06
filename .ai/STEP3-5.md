# Step 3.5 — Add the Shared WoW Money Component

## Goal

Provide a reusable Blazor display for signed prices in copper. [Step 3](STEP3.md)

## Deliverables

### Files to Create or Update

1. **`Components/Shared/WowMoney.razor`**
   - Accept a `long Copper` parameter. Convert using 100 copper to one silver and 100 silver to one gold.
   - Render gold (`g`), silver (`s`), and copper (`c`) spans. Show a single leading minus sign for negative values and handle the full `long` range, including `long.MinValue`.
   - Use tabular figures and the `currency-gold`, `text-secondary`, and `currency-copper` classes.
2. **`wwwroot/css/app.css`**
   - Reuse existing style tokens and add any missing currency or numeric classes needed by the component.

## Acceptance Checks

- Render zero, `12,345`, and `-12,345` copper. Verify the positive and negative examples both show magnitudes of 1 gold, 23 silver, and 45 copper, with a minus sign only on the negative value.
- Test the 99-to-100 and 9,999-to-10,000 copper transitions and both endpoints of the `long` range.
- In a browser, verify tabular figures and denomination colors in the dark theme.
