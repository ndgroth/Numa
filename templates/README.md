# Add a book to Numa

[Blue on the Fold](../../NumaData/templates/starter-book/book.json) is a short edition in the external development data folder. Run these commands from the Numa directory to validate and publish that edition locally.

```powershell
dotnet run --project src/Numa.Author -- validate ../NumaData/templates/starter-book
dotnet run --project src/Numa.Web -- --publish-book ../NumaData/templates/starter-book
```

To start a different title, copy the external folder under its own work ID, edit the ID, numeric edition, credit, and passages in `book.json`, and place its cover in `assets`. PostgreSQL keeps each published version available to its saved readings.

In the sample, take the proof to the window and examine the blue crosses. The `inspectAs` entry in `world.json` supplies the observation and records `examined-blue-crosses`. The `shift-guide` rule in `book.json` then becomes legal because Mara is in the paper store, has visited the press room and still holds the proof. Sending the sheets for folding without checking leads to a different ending.

For a new title, give each scene, fact and reusable action a stable ID. A scene without an ending needs a legal action in every reachable state. Put private author knowledge under `detail` and `continuity`; put only the observation a reader may receive under `description`. Use `publicFrom`, `scene:`, `requires:` and `visited:` to set its timing.

The starter uses format version 2. Set its narrative style and incidental policy for the new book, then associate scenes with the relevant environment IDs and containers. These values belong to the book, so a space station, historical mystery or contemporary drama can use different props and voices with the same engine. The [shared story format](../docs/story-format.md) describes the rest of the input and reading state.

The sample text and typographic cover were created for this template. The cover was generated with the built-in ImageGen tool from an original brief for the title in cobalt-blue letterpress lettering, cream paper, a narrow fold and two register marks.
