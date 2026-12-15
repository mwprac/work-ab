# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z LSP)

Status: szkic zweryfikowany z kodem i LSP; reguła tygodnia finansowego ustalona na podstawie OpenWiki.
Bazuje na `.plans/REZ-101.md` (commit `5f21796`). Oryginał pozostaje bez zmian.

## Jak weryfikowano

- Lokalny LSP `csharp-ls` 0.28.0: `findReferences`, `hover`, `documentSymbol` dla symboli projektu. Lokalnie pakiety NuGet nie są przywrócone, więc symbole z Dapper, `Microsoft.Data.Sqlite` i `Microsoft.Extensions.TimeProvider.Testing` nie są rozwiązywane (CS0246/CS0234 to artefakt środowiska, nie błąd kodu).
- Docker LSP `csharp-definition PLIK WIERSZ KOLUMNA metody` (instrukcja z `../../AGENTS.md`) dla typów zewnętrznych: `FinanceWeek` i `FakeTimeProvider`. Projekty przywracają się w kontenerze bez błędów.
- Zachowanie, którego LSP nie pokazuje (wartości zwracane przez `Bounds`, cofanie czasu przez `AdjustTime`), sprawdzono wcześniej wywołaniem bibliotek w skrypcie; oznaczono to niżej jako „runtime”.

## Wyniki weryfikacji

| Element planu | Dowód | Wynik |
|---|---|---|
| `Room` tylko dla `GET /rooms` | LSP `findReferences` `Room` (`RoomModels.cs:3`): tylko `RoomsController.cs:14` (typ zwracany `List`) i `:35` (konstrukcja). | Poprawne. Dodanie pola nie zmienia innych tras. |
| Strefa biura przez projekcję `RoomRow` | LSP `findReferences` `RoomRow` (`RoomsController.cs:78`, `file sealed record`): jedyne użycie to `QueryAsync<RoomRow>` w `:20`. Zapytanie wybiera tylko kolumny z `rooms`. | Wymaga zmiany: dołącz `offices` i dodaj `time_zone` do `RoomRow`. |
| Wstrzyknięcie `TimeProvider` | LSP `documentSymbol`: `RoomsController(Db db)` ma tylko `List` i `Availability`. `Program.cs:10` rejestruje `TimeProvider.System`, `ApiFactory.cs:27` podmienia na `Clock`. | Poprawne: dodaj parametr `TimeProvider` do konstruktora. |
| API `FinanceWeek` | Docker LSP (`RoomsController.cs:61:19`): `public static class FinanceWeek` z metodami `LocalDay(DateTimeOffset, TimeZoneInfo)`, `FollowingMidnightUtc(DateOnly, TimeZoneInfo)`, `Bounds(DateOnly, TimeZoneInfo)`. Lokalny `hover`: `DateOnly LocalDay(...)`, `DateTimeOffset FollowingMidnightUtc(...)`. `findReferences`: tylko `RoomsController.cs:61-62` (`Availability`). | Sygnatury w planie są poprawne. `Bounds` nie ma jeszcze użyć w aplikacji. |
| `Bounds` zwraca lokalne `DateTime` (`Kind = Unspecified`) i nie uwzględnia poniedziałku 00:00-05:59 | Runtime (LSP pokazuje tylko sygnaturę). | Kroki 3-4 planu (korekta o tydzień, `ConvertTimeToUtc`) są potrzebne. |
| `Clock.AdjustTime` | Docker LSP (`ApiFactory.cs:16:12`): `FakeTimeProvider` ma `GetUtcNow`, `SetUtcNow`, `Advance`, `AdjustTime(DateTimeOffset)`. Runtime: `AdjustTime` cofa czas, `SetUtcNow` w tył rzuca `ArgumentOutOfRangeException`. | Poprawne; nie zamieniać na `SetUtcNow`. |
| „Odizolowane dane w SQLite” | LSP `findReferences` `SeedAsync`: wywołanie w `Program.cs:34` z `TimeProvider` z DI, czyli z `Clock` w testach. Pętla `upcomingBookings` w `SqliteExtensions.cs:122-147` dodaje 20 rezerwacji `confirmed` na dni `now.Date + 1..5`, 09:00-15:00 UTC, sale 1-5 (po 4 na salę). | **Niekompletne.** Przy zegarze `2026-11-30T12:00:00Z` wszystkie 20 wpadają w bieżący tydzień Warszawy i zmieniają dokładne liczniki sal 1-5. |
| Wstawianie rezerwacji w teście | LSP `findReferences` `InsertBooking` (`SqliteExtensions.cs:151`): `private`, używany tylko przez seed. `Db` jest publiczne i ma `Open()`. | Test potrzebuje własnego wstawiania przez `Db.Open()` i Dapper. |
| Inne definicje tygodnia | LSP `findReferences` `OccupancyWindow.ForOffice`: tylko `OccupancyWindowTests.cs:13-14`. `BookingExportKey.Build`: brak użyć poza deklaracją. | Ostrzeżenie w planie pozostaje: nie używać ich w REZ-101. |

## Zakres

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Pobierz bieżący czas z `TimeProvider`.
Wyznacz bieżący tydzień osobno w strefie czasowej każdego biura, zgodnie z regułą tygodnia finansowego poniżej.
Zlicz potwierdzone rezerwacje, których początek przypada od początku tygodnia włącznie do końca tygodnia wyłącznie.

## Tydzień finansowy

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week` („Finance week”).

- Tydzień w każdym biurze zaczyna się w poniedziałek o 06:00 czasu lokalnego biura (włącznie).
- Kończy się przed 06:00 czasu lokalnego biura w następny poniedziałek (wyłącznie).
- Każde biuro używa własnej strefy czasowej: Warszawa `Europe/Warsaw`, Lizbona `Europe/Lisbon`.
- Rezerwację przypisuj do tygodnia według jej początku (`starts_at_utc`); liczą się tylko rezerwacje potwierdzone.
- Poniedziałek między 00:00 a 05:59 czasu lokalnego należy jeszcze do poprzedniego tygodnia.

## Kontrakt `Rezerwo.Finance.Weeks`

- `DateOnly FinanceWeek.LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` - lokalna data kalendarzowa.
- `(DateTime, DateTime) FinanceWeek.Bounds(DateOnly date, TimeZoneInfo zone)` - poniedziałek 06:00 i następny poniedziałek 06:00 czasu lokalnego (`Kind = Unspecified`) tygodnia, do którego należy data kalendarzowa.
- `DateTimeOffset FinanceWeek.FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)` - granica dnia, używana przez `Availability`; nie służy do wyznaczania tygodnia.

## Kroki implementacji

1. Zmień konstruktor na `RoomsController(Db db, TimeProvider time)` i pobierz `now = time.GetUtcNow()`.
2. W `List` rozszerz zapytanie o `JOIN offices o ON o.id=r.office_id` i kolumnę `o.time_zone`; dodaj `string time_zone` do `RoomRow` w tej samej kolejności co kolumny w `SELECT` (rekord pozycyjny mapowany przez konstruktor). Kwalifikuj kolumny aliasami, bo `id` i `name` występują w obu tabelach.
3. Dla każdego biura z wyniku: `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`, `day = FinanceWeek.LocalDay(now, zone)`, `(start, end) = FinanceWeek.Bounds(day, zone)`.
4. Przelicz `start` i `end` na UTC przez `TimeZoneInfo.ConvertTimeToUtc(..., zone)`. Jeśli `now` jest wcześniejsze niż `startUtc`, weź `FinanceWeek.Bounds(day.AddDays(-7), zone)` i przelicz ponownie.
5. Zlicz rezerwacje `status='confirmed'` per sala dla danego biura: `starts_at_utc >= @start AND starts_at_utc < @end`, z granicami jako `DateTime` UTC (`.UtcDateTime`), tak jak w `Availability` i `BookingService`.
6. Sala bez rezerwacji w wyniku zliczania dostaje `0`.
7. Dodaj `int weekly_booking_count` do `Room` (`RoomModels.cs`) i ustaw go w `RoomsController.List`. Nie zmieniaj `Office`, `RoomRequest` ani innych typów.

Nie używaj `OccupancyWindow.ForOffice` (tydzień od poniedziałku 00:00) ani `ISOWeek` z `BookingExportKey`: obie definicje tygodnia różnią się od reguły finansowej.

## Kryteria akceptacji

- Testy HTTP w `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` z `ApiFactory` i nagłówkiem `X-User-Id`.
- Ustaw zegar przez `app.Clock.AdjustTime(...)` przed pierwszym `CreateClient()`, bo seed (`Program.cs:34`) używa czasu zegara przy starcie hosta.
- Zegar `2026-11-30T12:00:00Z` (wcześniej niż domyślne `2026-12-01T09:00:00Z` w `ApiFactory`).
- Izolacja danych: po starcie hosta usuń rezerwacje z seeda (`DELETE FROM bookings`) przez `app.Services.GetRequiredService<Db>().Open()` i wstaw własne. Bez tego sale 1-5 mają po 4 dodatkowe rezerwacje w bieżącym tygodniu Warszawy.
- Wstawiaj rezerwacje bezpośrednio do SQLite przez Dapper z parametrami `DateTime` UTC, jak robi to `InsertBooking`, a nie przez `POST /bookings` (06:00 lokalnie łamie złotą regułę 3). Nie używaj literałów tekstowych ISO, bo `starts_at_utc` porównywane jest jako tekst.
- Sprawdź odpowiedź HTTP jako JSON (`JsonElement`), bez nowego typu odpowiedzi C#.
- Granice dla zegara `2026-11-30T12:00:00Z`:
  - Warszawa (CET, UTC+1): `2026-11-30T05:00:00Z` włącznie do `2026-12-07T05:00:00Z` wyłącznie.
  - Lizbona (WET, UTC+0): `2026-11-30T06:00:00Z` włącznie do `2026-12-07T06:00:00Z` wyłącznie.
- Rezerwacja potwierdzona zaczynająca się dokładnie na początku tygodnia jest uwzględniona, a zaczynająca się dokładnie na końcu nie.
- Rezerwacja `2026-11-30T05:30:00Z` liczy się w Warszawie (06:30 lokalnie), a w Lizbonie nie (05:30 lokalnie).
- Rezerwacja, która zaczęła się przed tygodniem i na niego nachodzi, nie jest liczona.
- Zegar `2026-11-30T04:59:00Z` (Warszawa 05:59, poniedziałek) daje tydzień `2026-11-23T05:00:00Z` - `2026-11-30T05:00:00Z`.
- Rezerwacja anulowana nie jest liczona. Aktywna sala bez pasujących rezerwacji ma licznik `0`.
- Filtry `officeId` i `equipment` działają jak dotąd, drugi bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole; `GET /rooms/{id}/availability` bez zmian.
- Asercje sprawdzają dokładne identyfikatory sal i ich liczniki.

## Uwaga: dostęp do licznika (do potwierdzenia z właścicielem zadania)

Reguła 9 epiku REZ-100 mówi, że liczniki sali widzi tylko office manager biura sali oraz administrator, „także przy odczycie przez API”.
`GET /rooms` (`RoomsController`) nie ma `[Authorize]` i jest dostępne dla pracowników, a ten plan zabrania zmian w odpowiedziach administracyjnych (`AdminRoomsController`, `office_manager,admin`).
OpenWiki tego nie rozstrzyga. Decyzja należy do właściciela zadania: inna trasa, pole zależne od roli albo świadome odstępstwo od REZ-100.
