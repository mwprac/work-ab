# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: szkic zweryfikowany z kodem; reguła tygodnia finansowego ustalona na podstawie OpenWiki.
Bazuje na `.plans/REZ-101.md` (commit `5f21796`). Oryginał pozostaje bez zmian.

Weryfikację wykonano przez czytanie kodu, refleksję na `Rezerwo.Finance.Weeks.dll` i `FakeTimeProvider` oraz wywołanie tych bibliotek w skrypcie. Bez LSP.

## Wynik weryfikacji

| Element planu | Wynik | Dowód w kodzie |
|---|---|---|
| `Room` używany tylko przez `GET /rooms` | Poprawne | `Room` tworzy tylko `RoomsController.List`; `AdminRoomsController` zwraca `new { id }` i `NoContent`, `Availability` zwraca anonimowe wiersze. Dodanie pola do `Room` nie zmienia innych tras. |
| Wstrzyknięcie `TimeProvider` do `RoomsController` | Poprawne | `Program.cs` rejestruje `TimeProvider.System` jako singleton; `ApiFactory` podmienia go na `FakeTimeProvider`. |
| Strefa biura przez projekcję `RoomRow` | Wymaga zmiany zapytania | Obecne zapytanie nie łączy `offices`; trzeba dodać `JOIN offices o ON o.id=r.office_id` i kolumnę `time_zone` do `RoomRow`. Strefy w danych: `Europe/Warsaw` (biuro 1), `Europe/Lisbon` (biuro 2). |
| Kroki 2-4 (`LocalDay`, `Bounds`, przeliczenie na UTC) | Poprawne | `LocalDay` zwraca `DateOnly`, `Bounds` zwraca lokalne `DateTime` z `Kind = Unspecified`, a dla poniedziałku 00:00-05:59 zwraca tydzień następny. Krok korygujący i `ConvertTimeToUtc` są potrzebne. Uproszczenie warunku: patrz krok 4 niżej. |
| Porównanie z `starts_at_utc` | Poprawne z zastrzeżeniem | `starts_at_utc` to kolumna `TEXT`. Cały kod zapisuje i porównuje ją przez parametry `DateTime` UTC (`.UtcDateTime`), więc format tekstu jest spójny. Test musi wstawiać rezerwacje tak samo, nie literałami ISO (`...T...Z`), bo porównanie jest tekstowe. |
| `Clock.AdjustTime` na chwilę wcześniejszą | Poprawne | `FakeTimeProvider.AdjustTime` w wersji 9.10.0 cofa czas; `SetUtcNow` w tył rzuca `ArgumentOutOfRangeException`. |
| „Odizolowane dane w SQLite” | **Niekompletne** | `ApiFactory` tworzy osobny plik bazy, ale `Program.cs` wywołuje `SeedAsync` z czasem zegara. Seed dodaje 20 nadchodzących rezerwacji (`now.Date + 1..5` dni, 09-15 UTC, sale 1-5, po 4 na salę). Przy zegarze `2026-11-30T12:00:00Z` wszystkie wpadają w bieżący tydzień Warszawy i psują dokładne liczniki. |
| Sala nieaktywna | Poprawne | Zapytanie filtruje `is_active=1`; sala 6 (Bzura) nie pojawi się na liście niezależnie od licznika. |
| Filtr `equipment` | Poprawne | Filtrowanie odbywa się w pamięci po zapytaniu, `StringComparer.OrdinalIgnoreCase`; licznik nie może go zmienić. |
| Nazwa pola w JSON | Poprawne | Domyślna polityka camelCase zmienia tylko pierwszą literę, więc `weekly_booking_count` w rekordzie daje `weekly_booking_count` w JSON, spójnie z `office_id` i `hourly_rate_minor`. |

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
- Rezerwację przypisuj do tygodnia według jej początku (`starts_at_utc`); liczą się tylko rezerwacje potwierdzone (`status='confirmed'`; w bazie występują tylko `confirmed` i `cancelled`).
- Poniedziałek między 00:00 a 05:59 czasu lokalnego należy jeszcze do poprzedniego tygodnia.

## Kontrakt `Rezerwo.Finance.Weeks`

- `FinanceWeek.LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` zwraca `DateOnly` - lokalną datę kalendarzową.
- `FinanceWeek.Bounds(DateOnly date, TimeZoneInfo zone)` zwraca `(DateTime Start, DateTime End)` z `Kind = Unspecified`: poniedziałek 06:00 i następny poniedziałek 06:00 czasu lokalnego tygodnia, do którego należy data kalendarzowa (niedziela należy do tygodnia z poprzedniego poniedziałku).
- `FinanceWeek.FollowingMidnightUtc` dotyczy granicy dnia i nie służy do wyznaczania tygodnia.

## Kroki implementacji

1. Dodaj `TimeProvider time` do konstruktora `RoomsController(Db db, TimeProvider time)` i pobierz `now = time.GetUtcNow()`.
2. Rozszerz zapytanie w `List` o `JOIN offices o ON o.id=r.office_id` i kolumnę `o.time_zone`; dodaj `string time_zone` do `RoomRow`. Kolejność i nazwy parametrów konstruktora `RoomRow` muszą odpowiadać kolumnom, bo Dapper mapuje rekord pozycyjny przez konstruktor.
3. Dla każdej różnej strefy (biura) z wyniku: `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`, `day = FinanceWeek.LocalDay(now, zone)`, `(start, end) = FinanceWeek.Bounds(day, zone)`.
4. Przelicz `start` i `end` na UTC przez `TimeZoneInfo.ConvertTimeToUtc(start, zone)`. Jeśli `now.UtcDateTime < startUtc`, weź `FinanceWeek.Bounds(day.AddDays(-7), zone)` i przelicz ponownie. Porównanie w UTC jest prostsze niż porównanie czasów lokalnych.
5. Zlicz rezerwacje per sala osobnym zapytaniem dla każdego biura: `SELECT room_id, COUNT(*) FROM bookings b JOIN rooms r ON r.id=b.room_id WHERE r.office_id=@officeId AND b.status='confirmed' AND b.starts_at_utc >= @start AND b.starts_at_utc < @end GROUP BY room_id`. Granice przekazuj jako `DateTime` UTC (`startUtc`, `endUtc`), jak w `BookingService` i `Availability`. Przy filtrze `officeId` licz tylko dla tego biura.
6. Sale bez wiersza w wyniku zliczania dostają `0` (np. `counts.GetValueOrDefault(r.id)`).
7. Dodaj `int weekly_booking_count` jako ostatni parametr `Room` w `RoomModels.cs` i ustaw go w `RoomsController.List`. Nie zmieniaj `RoomRequest`, `Office` ani innych typów.

Nie używaj `OccupancyWindow.ForOffice` (tydzień od poniedziałku 00:00) ani `ISOWeek` z `BookingExportKey`: obie definicje tygodnia różnią się od reguły finansowej.

## Kryteria akceptacji

- Testy HTTP w nowym pliku `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`, z `ApiFactory` i nagłówkiem `X-User-Id` jak w `HttpSmokeTests`.
- Ustaw zegar przez `app.Clock.AdjustTime(...)` **przed** pierwszym `CreateClient()`, bo seed uruchamia się przy starcie hosta z czasem zegara. Nie używaj `SetUtcNow` - nie cofa czasu.
- Zegar: `2026-11-30T12:00:00Z` (wcześniej niż domyślne `2026-12-01T09:00:00Z`).
- Izolacja danych: po `CreateClient()` usuń rezerwacje z seeda (`DELETE FROM bookings`) przez `app.Services.GetRequiredService<Db>().Open()`, a potem wstaw własne. Bez tego sale 1-5 mają po 4 dodatkowe rezerwacje z seeda w bieżącym tygodniu Warszawy.
- Wstawiaj rezerwacje przez Dapper z parametrami `DateTime` (`DateTimeKind.Utc`), tak jak `SqliteExtensions.InsertBooking`, a nie przez `POST /bookings`: granice tygodnia o 06:00 lokalnie łamią złotą regułę 3 (godziny pracy 08:00-20:00) i regułę 30 minut wyprzedzenia.
- Sprawdź odpowiedź HTTP jako `JsonElement[]`, bez nowego typu odpowiedzi C#.
- Granice tygodnia dla zegara `2026-11-30T12:00:00Z`:
  - Warszawa (CET, UTC+1): `2026-11-30T05:00:00Z` włącznie do `2026-12-07T05:00:00Z` wyłącznie.
  - Lizbona (WET, UTC+0): `2026-11-30T06:00:00Z` włącznie do `2026-12-07T06:00:00Z` wyłącznie.
- Rezerwacja potwierdzona zaczynająca się dokładnie na początku tygodnia jest uwzględniona, a zaczynająca się dokładnie na końcu nie.
- Rezerwacja `2026-11-30T05:30:00Z` liczy się w Warszawie (06:30 lokalnie), a w Lizbonie nie (05:30 lokalnie, poprzedni tydzień).
- Rezerwacja, która zaczęła się przed początkiem tygodnia i na niego nachodzi, nie jest liczona.
- Zegar w poniedziałek przed 06:00 czasu lokalnego (Warszawa `2026-11-30T04:59:00Z`) daje granice poprzedniego tygodnia (`2026-11-23T05:00:00Z` - `2026-11-30T05:00:00Z`).
- Rezerwacja anulowana nie jest liczona. Aktywna sala bez pasujących rezerwacji ma `weekly_booking_count = 0`. Sala nieaktywna (6, Bzura) nie występuje na liście.
- `GET /rooms?officeId=2` zwraca tylko sale 7, 8, 9 z licznikami Lizbony; `GET /rooms?equipment=TABLICA` zwraca sale 1, 2, 3, 8 (wielkość liter bez znaczenia).
- Tylko `GET /rooms` zwraca nowe pole; `GET /rooms/{id}/availability` się nie zmienia.
- Asercje sprawdzają dokładne identyfikatory sal i ich liczniki.

## Uwaga: dostęp do licznika (do potwierdzenia z właścicielem zadania)

Reguła 9 epiku REZ-100 mówi, że liczniki sali widzi tylko office manager biura sali oraz administrator, „także przy odczycie przez API”.
`GET /rooms` (`RoomsController`) nie ma `[Authorize]` i jest dostępne dla pracowników, a ten plan zabrania zmian w odpowiedziach administracyjnych (`AdminRoomsController`, `office_manager,admin`).
OpenWiki tego nie rozstrzyga. Decyzja należy do właściciela zadania: inna trasa, pole zależne od roli albo świadome odstępstwo od REZ-100.

## Wpływ poza API

- `web/packages/api-client` mapuje `/rooms` przez `mapRoom` i ignoruje nieznane pola; nowe pole jest addytywne. Zmiana UI jest poza zakresem.
- Zgodnie z `AGENTS.md` sprawdź testy w `../rezerwo-e2e`, które czytają `/rooms`, zanim zmiana trafi do PR-a.
