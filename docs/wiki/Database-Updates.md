# Database updates

A hosted project keeps database update scripts in `SchemaUpdates/` next to its `.notproject` file. The build embeds the SQL scripts in the model assembly. At startup, `app.UpdateNotSchema(...)` applies pending scripts in filename order in a transaction. The database records applied scripts in `__NotSchemaVersion`.

## Generate and review an update

1. Save a model change in the designer's **Model** tab. For changes made directly to YAML, use **Update schema** there.
2. The designer builds the application and compares the resulting schema with `SchemaUpdates/schema.json`, the snapshot of the schema described by the scripts. It writes the next SQL script when the schema changes. The designer also runs the comparison when the open project's modules or languages change.
3. Review the SQL, especially changes marked as potentially losing data. Add SQL for data moves or corrections to the new script or write a separate update script.
4. Commit the declarations, the new script, and the updated snapshot together.

Tables and columns are matched by model identifiers, including class IDs (`cid`) and property and association IDs. Keeping those IDs through a rename lets the update preserve existing data. In Development, the host can warn when the model contains changes the scripts do not cover.

## Review localization changes

Removing a non-invariant language drops its localized columns and the texts they contain. Changing the first language in the list reinterprets the existing main column as the new invariant language. The generated update drops the former secondary column for that language when it exists. If its translations must survive, explicitly move the relevant values in SQL before dropping the column.

See the sample's [schema update files](../../Tests/NotFramework.Sample.Model/SchemaUpdates) and [startup code](../../Samples/NotFramework.Sample.Web/Program.cs).

[Back to the wiki](Home.md)
