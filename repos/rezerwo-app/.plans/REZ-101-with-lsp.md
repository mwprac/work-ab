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

Zwracaj tygodniową liczbę rezerwacji sal na nowej trasie `GET /admin/rooms/weekly-counts` w `AdminRoomsController` (`Authorize(Roles = "office_manager,admin")`).
Odpowiedź: tablica `{ "room_id", "office_id", "weekly_booking_count" }` dla aktywnych sal, posortowana po `room_id`.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Office manager widzi tylko sale swojego biura; administrator wszystkie. Opcjonalny `officeId`: administrator filtruje, office manager z cudzym biurem dostaje 403.
`GET /rooms`, typ `Room`, odpowiedź o dostępności i istniejące akcje administracyjne pozostają bez zmian.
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

1. Dodaj serwis `WeeklyBookingCounter(Db db, TimeProvider time)` w `Rooms/WeeklyBookingCounter.cs` i zarejestruj go jako singleton w `Program.cs`.
2. `ForActiveRooms(int? officeId)`: pobierz aktywne sale z `JOIN offices` (`r.id`, `r.office_id`, `o.time_zone`), opcjonalnie filtrowane po biurze.
3. Dla każdego biura z wyniku: `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`, `day = FinanceWeek.LocalDay(now, zone)`, `(start, end) = FinanceWeek.Bounds(day, zone)`.
4. Przelicz `start` i `end` na UTC przez `TimeZoneInfo.ConvertTimeToUtc(..., zone)`. Jeśli `now` jest wcześniejsze niż `startUtc`, weź `FinanceWeek.Bounds(day.AddDays(-7), zone)` i przelicz ponownie.
5. Zlicz rezerwacje `status='confirmed'` per sala danego biura: `starts_at_utc >= @start AND starts_at_utc < @end`, z granicami jako `DateTime` UTC.
6. Sala bez rezerwacji w wyniku zliczania dostaje `0`.
7. Dodaj rekord `RoomWeeklyCount(int room_id, int office_id, int weekly_booking_count)` w `RoomModels.cs`. `Room` bez zmian.
8. W `AdminRoomsController` dodaj akcję `GET weekly-counts`: `officeId` spoza `AllowedOffice` daje `Forbid()`; administrator dostaje `ForActiveRooms(officeId)`, office manager `ForActiveRooms(własne biuro z claimu office_id)`.

Nie używaj `OccupancyWindow.ForOffice` (tydzień od poniedziałku 00:00) ani `ISOWeek` z `BookingExportKey`: obie definicje tygodnia różnią się od reguły finansowej.

## Kryteria akceptacji

- Testy HTTP w `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` z `ApiFactory` i nagłówkiem `X-User-Id`, na trasie `GET /admin/rooms/weekly-counts` (kryteria tygodnia sprawdzane jako administrator).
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
- Filtr `officeId` na nowej trasie zawęża wynik do sal biura.
- Dostęp: pracownik dostaje 403; brak lub nieznany `X-User-Id` daje 401, jak na innych trasach `/admin/rooms`; office manager Warszawy widzi tylko sale Warszawy, a z `officeId=2` dostaje 403; administrator widzi sale obu biur.
- `GET /rooms` nie zawiera `weekly_booking_count` (pracownik i office manager), zgodnie z `../rezerwo-e2e/tests/api-rooms.spec.ts`; `GET /rooms/{id}/availability` bez zmian.
- Asercje sprawdzają dokładne identyfikatory sal i ich liczniki.

## Decyzja: dostęp do licznika

Reguła 9 epiku REZ-100: liczniki sali widzi tylko office manager biura sali oraz administrator, także przez API; pracownik ich nie widzi.
`GET /rooms` nie ma `[Authorize]` i korzysta z niego aplikacja pracownika, więc licznik nie może się tam pojawić.
Właściciel zadania wybrał wariant 1: osobna trasa `GET /admin/rooms/weekly-counts` w `AdminRoomsController`, który ma już `Authorize(Roles = "office_manager,admin")` i sprawdzanie biura managera (`AllowedOffice`). Szczegóły w `.plans/REZ-101-clarifications.md`.
