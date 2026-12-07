# Step 2.6: Migrations & Registration

## Goal
Generate database migrations for the new entities and update `Program.cs` to register the new services.

## Deliverables

### Files to Create/Update

1. **Database Schema Migration**
   - Verify that app startup applies the existing `CreateAuctionSchema` migration under the [database replacement policy](CONTEXT.md#database-replacement-policy).

2. **`Data/AppDbContext.cs`** (UPDATE)
   - Already exists from Step 1
   - Add DBSets and Fluent API configurations per STEP2-1.md
   - Add indexes for `Faction.Name`, `ImportedFile.FileHash`, and all `AuctionEntry` indexes

3. **`Program.cs`** (UPDATE)
   - Register new services:
     ```csharp
     builder.Services.AddScoped<IAuctioneerParser, AuctioneerParser>();
     builder.Services.AddScoped<IScanImportService, ScanImportService>();
     // or use transient if stateless enough
     ```

4. **Update `STATE.md`** (UPDATE)
   - Document completed entities: `Faction`, `ImportedFile`, `AuctionEntry`
   - Document registered services: `AuctioneerParser`, `ScanImportService`
   - Document new route: `/upload`
   - Document indexes added to DbContext

### Output

After completion, output the updated `.ai/STATE.md` with:
- List of all entities defined
- List of all services registered
- List of routes available
- Migration applied (`CreateAuctionSchema`)
