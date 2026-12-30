# FlashMemo

FlashMemo is an offline Windows app for creating and reviewing front/back flashcards with configurable spaced repetition. It's designed for use on a single device.

![Review workflow](Assets/Screenshots/review.png)

*Review cards with clear answer choices and a preview of the resulting interval.*
## Download

[Download the latest FlashMemo release](https://github.com/Nightlite185/FlashMemo/releases/latest)

Run the Windows x64 executable with the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) installed. Third-party acknowledgments are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

## Inspiration

FlashMemo is inspired by Anki's approach to spaced repetition. Its scheduling implementation, desktop architecture, interface, and supporting features were developed independently for this project.

## Highlights

- Review cards using **Again**, **Hard**, **Good**, and **Easy**, with a forecast of the resulting interval before committing an answer.
- Organize cards into nested decks and rearrange the hierarchy with drag and drop.
- Configure scheduling per deck through reusable presets:
  - learning-stage durations;
  - interval multipliers;
  - daily lesson and review limits;
  - card ordering and sorting.
- Create and edit formatted front/back notes and manage reusable tags for each profile.
- Browse, search, sort, and filter cards by deck, tag, state, status, dates, and interval.
- Perform bulk card operations including moving, rescheduling, postponing, burying, suspending, forgetting, and deleting.
- Import **CSV** and **TXT** cards into a selected deck, or export selected decks and their subdecks with configurable TXT separators and selectable CSV columns.
- Back up and restore complete profiles using versioned **FlamePKG** files.
- Track study activity through a yearly heatmap, review streaks, answer ratios, average answer time, and review-volume statistics.
- Maintain independent local profiles, preferences, and session state for multiple users.

## Interface

### Organize knowledge hierarchically

Group cards into nested decks and use parent decks to study an entire subject at once.

![Nested deck organization and review heatmap](Assets/Screenshots/homepage.png)

### Find and manage cards

In Browse, you can show, hide, resize, or reorder columns and sort cards by column.

The **Due**, **Buried**, and **Suspended** filters each have three states. A check mark shows cards with that status, an empty box shows cards without it, and the mixed state leaves that status unfiltered.

![Card browser with filters](Assets/Screenshots/browse.png)

### Create and edit formatted cards

While typing a tag, press `Tab` to cycle through visible suggestions and `Enter` to select one. The suggestions skip tags already assigned to the card.

![Rich card editor](Assets/Screenshots/editor.png)

### Check for duplicate cards

FlashMemo warns before saving a new or edited card when both sides match an existing note anywhere in the current profile. Matching uses plain text, so changes to rich-text formatting alone still produce a match. Letter case and spaces count. You can save the card after reviewing the warning or turn off **Check for duplicate cards** in **User Options**.

Duplicate checks also include cards imported from CSV or TXT.

### Use keyboard shortcuts

Tooltips identify icon buttons, and context menus show shortcuts for supported actions.

| Where | Shortcut | Action |
| --- | --- | --- |
| Decks | `Enter` or `Space` | Start reviewing the focused deck |
| Browse | `Enter` or `Space` | Open the focused card in the editor |
| Decks or Browse | `Delete` | Delete the selected decks or cards using the current confirmation settings |
| Switch User | `Delete` | Remove the selected inactive profile using the current confirmation settings |

### Manage tags

Open **More actions** → **Tag Manager** to add or rename tags and remove selected tags from your profile. Deleting a tag removes it from every card that uses it. You can control the deletion prompt in **User Options**.

Tag names use printable ASCII characters, excluding commas. FlashMemo trims leading and trailing spaces and preserves spaces inside a name. Names are case-insensitive, so `Biology` and `biology` refer to the same tag. Card fronts and backs support Unicode.

If a profile contains older tags with commas, control characters, or non-ASCII characters, FlashMemo prompts you to clean them up before signing in. Rename or delete the highlighted tags, then close Tag Manager to continue. If invalid names remain, you can choose another profile or exit.

### Export your cards

Select one or more decks, open the context menu, and choose **Export**. Cards in their subdecks are included automatically. Exported front/back content is plain text, with formatting removed.

- **TXT:** choose the separator between the front and back, and between notes.
- **CSV:** choose which columns to include, such as front/back content, deck paths, tags, due dates, and scheduling metadata. `State` is selected by default and can be turned off. Keep it selected to preserve review or learning state when reimporting. Deck paths start at the selected deck, for example `Languages/Spanish/Verbs` when exporting `Languages`.

Existing files require confirmation before they are replaced. Export writes a temporary file before replacing the destination, and failed writes can be retried.

![CSV export options](Assets/Screenshots/export_menu.png)

### Import cards

Select one destination deck in **Decks**, open its context menu, and choose **Import**. CSV and TXT files must use UTF-8, with or without a byte order mark (BOM). FlashMemo skips cards with a blank front or back and reports how many it imported.

**TXT** imports use the separators you choose in the dialog. By default, each line is one card and ` - ` separates its front and back, as in `Capital of Poland? - Warsaw`. Match these settings to the file when importing a TXT export.

**CSV** files need a comma-separated header row containing `Front content` and `Back content`. Optional columns can carry tags and scheduling data. Put multiple tags in one quoted, comma-separated field. Every card goes into the selected destination deck, and the `Deck` column serves as a reference.

All CSV date fields use `dd/MM/yyyy` with literal slashes on import and export. For example, `12/05/2026` means 12 May 2026.

Include `State` and the relevant scheduling columns to carry review or learning schedules into the destination deck. A missing `State` starts the card as new. Values in `Interval days` must be between 0 and 3,650 days. Review cards with a zero or missing interval use the destination deck's graduation interval, and learning cards use its learning-stage durations.

```csv
Front content,Back content,Tags,State,Due date,Interval days
Capital of Poland?,Warsaw,"geography,Europe",Review,12/05/2026,14
```

FlashMemo remembers separate import and export folders. Those folders are shared by all profiles and apply to CSV, TXT, and FlamePKG transfers.

### Back up and restore a profile

A FlamePKG backup includes your deck hierarchy, cards with rich-text formatting, tags, scheduling state, review history, deck presets, and preferences. Session state such as saved Browse filters stays on the original installation.

Open **Choose user** at startup or via **Switch user**. To back up a profile, use its **Export user** button and choose where to save the `.flamepkg` file. To restore it, select **Import** at the bottom of the chooser and select the package. You can enter a different name before confirming. Each restore creates a new local profile with a unique name.

FlashMemo validates profile data and card formatting before saving an export or a restore. When replacing an existing backup, it writes the new package to a temporary file first.

#### Open a backup from File Explorer

Run the downloaded FlashMemo executable once to register the file type in Windows. Then double-click a `.flamepkg` file, or right-click it and choose **Open with → FlashMemo**. FlashMemo opens **Choose user** and tries to import the package as a new profile automatically, even if the app is already running.

If the automatic import needs attention, the import dialog opens with the package path filled in. If the name is already in use, enter a unique name and confirm. If the chooser is busy, finish the current action and try again. If a separate window such as the card editor is open, save your work and close it before opening the package again.

### Track study progress

Review lifetime activity, answer behavior, study pace, peak hours, and streaks from the statistics dashboard.

![Study statistics dashboard](Assets/Screenshots/stats.png)

### Configure the scheduler

<details>
<summary>View deck scheduling options</summary>

![Deck scheduling options](Assets/Screenshots/deck_options.png)

</details>

## Engineering highlights

- **MVVM architecture** built with CommunityToolkit.Mvvm and view-model factories.
- **Dependency injection** for repositories, services, factories, database contexts, and navigation infrastructure.
- **Separated domain and persistence models**, keeping scheduling behavior independent from EF Core entities.
- **Service and repository layers** for querying, persistence, statistics, deck-tree construction, and session management.
- **Event-driven view-model coordination** so open screens can refresh after domain or settings changes.
- **SQLite integration tests** that exercise real EF Core query translation rather than relying only on mocked repositories.
- **Focused domain tests** covering scheduling transitions, daily limits, statistics, session isolation, persistence, and review workflows.

## Tech stack

| Area | Technology |
| --- | --- |
| Language and runtime | C# / .NET 10 |
| Desktop UI | WPF / XAML |
| Architecture | MVVM, dependency injection, repository and service layers |
| Persistence | Entity Framework Core, SQLite, EF Core migrations |
| MVVM tooling | CommunityToolkit.Mvvm |
| Object mapping | AutoMapper |
| Import and export | CsvHelper, System.Text.Json, conversion between plain text and WPF rich text |
| Testing | xUnit, FluentAssertions, Moq.AutoMock, in-memory SQLite |

## Project structure

```text
FlashMemo/
├── Model/
│   ├── Domain/          # Scheduling rules and domain types
│   └── Persistence/     # EF Core entities and DbContext
├── Repositories/        # Data-access abstractions and implementations
├── Services/            # Application logic, queries, navigation, and statistics
├── ViewModel/           # Window, popup, wrapper, and factory view models
├── View/                # WPF windows and user controls
├── Helpers/             # UI behaviors, converters, and shared utilities
├── Migrations/          # EF Core database migrations
└── Tests/               # Unit and SQLite-backed integration tests
```

## Getting started

### Requirements

- Windows 10 or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

FlashMemo uses Syncfusion WPF controls. When building from source, obtain your own valid Syncfusion license or trial and save its key in `SyncfusionLicense.txt` in the project root. This file is ignored by Git and embedded during the build, so rebuild after adding or changing it. If the file is missing or empty, FlashMemo leaves licensing warnings to Syncfusion instead of throwing a startup exception. See [Syncfusion's WPF licensing guide](https://help.syncfusion.com/wpf/licensing/overview).

### Run locally

```powershell
dotnet restore FlashMemo.sln
dotnet run --project FlashMemo.csproj
```

On first launch, FlashMemo creates its SQLite database and applies the included migrations automatically. Application data is stored under:

```text
%APPDATA%\FlashMemo\Data\flashmemo.db
```

No account, cloud service, or external database is required.

## Running the tests

[![Tests](https://github.com/Nightlite185/FlashMemo/actions/workflows/tests.yml/badge.svg)](https://github.com/Nightlite185/FlashMemo/actions/workflows/tests.yml)

GitHub Actions runs model, service, and view-model tests on Windows with .NET 10 for pushes and pull requests. Run the full suite locally on Windows to include the WPF view tests. Some of those tests need the Syncfusion key described above.

From the repository root, run the following command in PowerShell.

```powershell
dotnet test FlashMemo.sln --configuration Release
```

The suite covers scheduling, uses SQLite to test EF Core queries, and exercises profile round trips with shared references and import rollback.