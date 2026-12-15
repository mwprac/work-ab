# REZ-101: Mapa wpływu zmiany początku tygodnia

Zakres: skutki przyjęcia tygodnia finansowego (poniedziałek 06:00 czasu lokalnego biura, `.plans/REZ-101.md`) w `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`. Analiza statyczna kodu, bez uruchamiania testów i bez zmian w kodzie.

## Definicje tygodnia obecne w kodzie

| # | Definicja | Gdzie |
|---|---|---|
| A | Poniedziałek 06:00 lokalnie (finansowy, docelowy dla REZ-101) | `.plans/REZ-101.md`, `Rezerwo.Finance.Weeks.FinanceWeek` |
| B | Poniedziałek 00:00 lokalnie | `OccupancyWindow.ForOffice`, `raport_tygodniowy._week_bounds`, `definicje.md`, `occupancyCaption`, fikstury e2e |
| C | Tydzień ISO (poniedziałek, numeracja ISO) | `BookingExportKey.Build`, `admin-kpi.json` |
| D | Kubełki 7-dniowe od epoki `2025-01-06` (poniedziałek), granularność dnia | `OccupancyCacheKey.ForOffice`, `finance_partition.partition_key` |
| E | `%W` SQLite (tydzień od poniedziałku, tydzień 00 przed pierwszym poniedziałkiem roku) | `sql/room_history.sql` |
| F | Okno kroczące 7 dni (nie zależy od początku tygodnia) | `rolling_activity.py`, `sql/data_freshness.sql` |

## Kluczowa obserwacja (ustalenie)

Rezerwacje tworzone przez API muszą mieścić się w godzinach pracy biura 08:00–20:00 (`BookingService.cs:41-44`, `:119-122`, kod `outside_office_hours`). Dane startowe (`SqliteExtensions.SeedAsync`) zaczynają się o 09:00–15:00 UTC. Żadna rezerwacja z API ani z seeda nie zaczyna się więc w poniedziałek między 00:00 a 05:59 czasu lokalnego.

Wniosek: definicje A i B zliczają **ten sam zbiór rezerwacji dla tego samego tygodnia**. Różnią się w dwóch sytuacjach:

1. **Chwila „teraz” w poniedziałek 00:00–05:59 czasu lokalnego.** A wybiera jeszcze poprzedni tydzień, B już nowy. API i raport pokażą wtedy różne liczby dla „bieżącego tygodnia”. W Warszawie to przedział 23:00Z (niedz.)–05:00Z (pon.) zimą, w Lizbonie 00:00Z–06:00Z zimą.
2. **Dane spoza godzin pracy**, czyli rezerwacje wstawione bezpośrednio do bazy, dane historyczne albo dane sprzed zmiany godzin biura. Rezerwacja z poniedziałku 00:00–05:59 lokalnie trafia w A do poprzedniego tygodnia, a w B do nowego.

Zmiany czasu w UE następują w niedzielę o 01:00 UTC, więc granica „poniedziałek 06:00” nigdy nie trafia na godzinę nieistniejącą ani podwójną.

---

## rezerwo-app

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List`, konstruktor `RoomsController(Db db)` | Główne miejsce zmiany. Kontroler nie ma dziś `TimeProvider`. Zapytanie nie łączy `offices`, więc strefy biura brak w danych. Wynik `List` zmieni kształt odpowiedzi `GET /rooms`. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `file record RoomRow` | Brak `time_zone`. Bez rozszerzenia projekcji (JOIN `offices`) nie da się wyznaczyć tygodnia per biuro. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `Availability` (używa `FinanceWeek.LocalDay`, `FinanceWeek.FollowingMidnightUtc`) | Zmiana go nie dotyczy, bo liczy granicę dnia, nie tygodnia. Współdzieli bibliotekę `Rezerwo.Finance.Weeks` z nową logiką. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `record Room` | Nowe pole zmienia kontrakt `GET /rooms`. `Room` nie jest używany przez `AdminRoomsController` (ten zwraca `{ id }` albo `NoContent`), więc odpowiedzi administracyjne się nie zmienią. |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | Definicja B. W kodzie produkcyjnym nieużywana, wywołują ją tylko testy. Jeśli ktoś „poprawi” ją na 06:00 zamiast użyć `FinanceWeek`, zepsuje `OccupancyWindowTests`. Plan zabrania jej użycia. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs` | `Office_local_midnight_rotates_the_bucket` | Asercja `current.Start == 2026-12-13T23:00:00Z` (poniedziałek 00:00 Warszawa) przypina definicję B. Przechodzi, dopóki `OccupancyWindow` zostaje bez zmian. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` (`ISOWeek`) | Definicja C. Brak wywołań w kodzie (`internal static`, nieużywana). Nie zmienia działania, ale jest trzecią, niespójną definicją. Plan zabrania jej użycia. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` | Definicja D, z granularnością dnia. Brak wywołań. Gdyby posłużyła do cache licznika z REZ-101 (wymaganie 4: świeżość do minuty), klucz zmieniałby się w poniedziałek o 00:00, a tydzień finansowy o 06:00. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `NextWeeklyOccurrence` | +7 dni. Początek tygodnia go nie dotyczy. |
| `api/src/Rezerwo.Api/Billing/BillingService.cs` | zapytania `strftime('%Y-%m', starts_at_utc)` | Okres miesięczny (UTC). Zmiana go nie dotyczy. |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs` | walidacja `outside_office_hours` | Uniemożliwia tworzenie przez API rezerwacji na granicach 06:00, dlatego testy granic muszą wstawiać dane bezpośrednio do SQLite (plan to uwzględnia). |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `ApiFactory.Clock` (domyślnie `2026-12-01T09:00:00Z`, wtorek) | Przy domyślnym zegarze definicje A i B dają identyczne granice tygodnia, więc testy, które go nie przestawią przez `AdjustTime`, nie wykryją pomyłki A/B. |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs` | `Seeded_http_endpoints_do_not_return_server_errors`, `Lisbon_room_availability_resolves_office_time_zone` | Sprawdzają tylko status i pole `name`/`id`. Nowe pole ich nie psuje. Zepsują się, jeśli `List` rzuci wyjątek, np. przez brak strefy biura albo `TimeZoneInfo.FindSystemTimeZoneById`. |
| `web/packages/api-client/src/index.ts` | `ApiRoom`, `mapRoom`, `getRooms` | `mapRoom` mapuje pola jawnie, więc dodatkowe pole jest ignorowane. Działanie UI się nie zmienia. |
| `web/packages/api-client/src/index.test.ts` | „maps rooms and uses the seeded employee…” | `toEqual` na zmapowanym `Room`, a mock nie zawiera nowego pola. Wynik bez zmian. |
| `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Podpis zakresu „pon–niedz” (definicja B, tylko daty). Dziś nigdzie nie importowany. |
| `tickets/REZ-100.md` | reguła 6, „Później w tym story: zgodność z raportem tygodniowym” | Epik wymaga, by licznik i raport tygodniowy pokazywały tę samą liczbę. Raport używa definicji B (patrz `rezerwo-reports`). To bezpośredni konflikt z definicją A. |

### Przypuszczenia

- `occupancyCaption` zostanie użyty w osobnym zadaniu, które pokaże licznik w panelu managera (REZ-100, story 1). Wtedy podpis „pon–niedz” nie odda granicy 06:00. Najpewniej nie ma to znaczenia dla użytkownika, bo rezerwacje 00:00–06:00 są niemożliwe, ale w poniedziałek rano podpis wskaże nowy tydzień, a licznik będzie liczył stary.
- `OccupancyWindow`, `BookingExportKey` i `OccupancyCacheKey` wyglądają na pozostałości albo pułapki: nazwy sugerują związek z licznikiem lub eksportem finansowym, choć nic ich nie woła. Ryzyko polega na tym, że zostaną użyte omyłkowo.
- `Bounds` zachowuje się dla poniedziałku 00:00–05:59 tak, jak opisuje plan (zwraca tydzień następny). Opieram się na sekcji „Kontrakt” w `.plans/REZ-101.md`. W tej sesji nie weryfikowałem tego refleksją ani wywołaniem.

---

## rezerwo-e2e

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | **Test się wysypie** po dodaniu pola do `GET /rooms`: `Object.keys(room).sort()` porównuje z dokładną listą 7 kluczy. Uruchamia się tylko z ustawionym `REZERWO_API_URL` (projekt `api` w `playwright.config.ts`). Bez tej zmiennej test jest pomijany i regresja przejdzie niezauważona. Skutek wynika ze zmiany kontraktu, nie z samego początku tygodnia. |
| `tests/admin-rooms.spec.ts` | „pokazuje sale biura i przełącza miasta” | Dokładna lista nagłówków kolumn. REZ-101 jej nie zmienia (UI poza zakresem). Wysypie się dopiero w zadaniu, które doda kolumnę licznika. |
| `tests/booking.spec.ts` | oba testy | Działają na danych przykładowych (`sampleRooms`), bez API. Zmiana ich nie dotyczy. |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Fikstura koduje definicję B: przy `now = 2026-12-13T23:00:00Z` (poniedziałek 00:00 Warszawa) oczekuje `bookings_in_week: 1`. W definicji A w tej chwili trwa jeszcze tydzień 2026-12-07 05:00Z – 2026-12-14 05:00Z, więc obie rezerwacje (`22:59:59Z`, `23:00:00Z`) należą do bieżącego tygodnia i wynik to 2. Nazwa pola `bookings_in_week` różni się od `weekly_booking_count`. Fikstura nie jest importowana przez żaden spec, więc dziś nie wpływa na wynik testów. |
| `tests/fixtures/admin-kpi.json` | `nextGroupAt: "2027-01-04T00:00:00+01:00"`, grupy `2026-P52/P53` | Definicja C, zmiana grupy o północy. W definicji A zmiana nastąpiłaby o 06:00. Nieimportowana. |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Kubełek: poniedziałek (data, bez godziny). Nieimportowany. |
| `tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek: 1` | Poniedziałek jako pierwszy dzień kalendarza, na poziomie dni. Zgodny z A co do dnia. Nieimportowany. |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Wiersz tygodnia identyfikowany datą poniedziałku (`2026-12-07`) dla `requestedDate: 2026-12-10`. Na poziomie dat zgodny z A. Nieimportowany. |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | +7 dni. Początek tygodnia go nie dotyczy. |

### Przypuszczenia

- Nieużywane fikstury (`occupancy-response`, `admin-kpi`, `finance-csv`, `ledgerBucket`) to materiał pod przyszłe testy panelu i eksportu z REZ-100. Jeśli zostaną podłączone bez aktualizacji, utrwalą definicję B albo C i będą sprzeczne z licznikiem API.
- `finance-csv.ts` i `ledgerBucket` sugerują nazwą związek z „tygodniem finansowym”. Przy danych tylko z godzin pracy ich wyniki się nie zmienią, ale przy danych z poniedziałku 00:00–05:59 dzień nie wystarczy do przypisania tygodnia.

---

## rezerwo-reports

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `definicje.md` | sekcje „Week”, „Bookings in a week”, „Field name in other systems” | Kanoniczna definicja dla raportów: poniedziałek 00:00 (B). Dokument mówi, że „inne systemy pokazujące te same liczby powinny dawać te same wyniki” i że pole nazywa się `bookings_in_week`. Plan REZ-101 łamie oba wymagania (06:00 i `weekly_booking_count`). |
| `raport_tygodniowy.py` | `_week_bounds`, `rows_for_report` | Definicja B. Raport czyta bazę SQLite bezpośrednio i nie zależy od API, więc zmiana w API nie zmienia jego wyników. Rozbieżność z licznikiem API pojawi się w obu sytuacjach z sekcji „Kluczowa obserwacja”. |
| `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Przypina B: o `2026-12-13T23:30Z` (poniedziałek 00:30 Warszawa) oczekuje 2. Po wyrównaniu raportu do A wynik to 1 (tydzień 7–14.12 do 05:00Z), **test się wysypie**. |
| `tests/test_raport.py` | `test_boundary_and_dst_week_end_are_local_boundaries` | Przypina B: oczekuje 1 dla rezerwacji `22:59:59Z`/`23:00:00Z` (grudzień) i `21:59:59Z`/`22:00:00Z` (marzec, zmiana czasu). W A obie rezerwacje każdej pary leżą przed poniedziałkiem 06:00, więc wynik to 2 i **test się wysypie** po wyrównaniu. |
| `tests/test_raport.py` | pozostałe testy (`cancelled…`, `uses_starts_not_created_at`, `without_active_rooms…`, `json_export_uses_bookings_in_week`) | Rezerwacje o 09:00Z w środku tygodnia, więc wynik jest ten sam w A i B. Test JSON przypina nazwę `bookings_in_week`. |
| `exports/finance_partition.py` | `partition_key` | Definicja D (7-dniowe okresy od poniedziałku 2025-01-06, wejście `date`). Bez godziny nie może wyrazić granicy 06:00. Nazwa sugeruje „finanse”. |
| `tests/test_export_contract.py` | `test_first_batch_after_holiday_rotates_partition` | Przypina zmianę okresu z niedzieli 12.01 na poniedziałek 13.01.2025 (na poziomie dat). Zmiana go nie dotyczy, dopóki wejściem jest data. |
| `sql/manager_digest.sql` | CTE `cutoff` (`strftime('%w')`) | Tydzień od poniedziałku na datach lokalnych (`booking_day_local`). Nie wyrazi 06:00. Tabela `room_occupancy_day` nie istnieje w schemacie aplikacji (`001_init`, `002_billing`) i plik nie jest nigdzie używany. |
| `sql/room_history.sql` | `strftime('%Y-P%W', …)` | Definicja E, różna także od ISO (C) na przełomie roku. Ta sama tabela spoza schematu, nieużywany. |
| `sql/office_utilization.sql` | `date_trunc('week', … AT TIME ZONE …)` | Składnia PostgreSQL (tydzień ISO od 00:00). Tabela `booking_fact` spoza schematu, nieużywany. |
| `sql/data_freshness.sql`, `exports/rolling_activity.py` | `seen_last_week`, `last_week_activity` | Okno kroczące 7 dni. Początek tygodnia ich nie dotyczy. |

### Przypuszczenia

- Pliki `sql/*.sql` pochodzą z innego źródła danych (hurtownia, PostgreSQL) albo z przyszłego modelu dziennego. W tym repozytorium nie zmieniają działania, ale każdy z nich przyjmuje inną definicję tygodnia niż A.
- Jeśli `finance_partition` zasila eksport finansowy, to partycje zgodne z tygodniem finansowym wymagałyby przekazywania „dnia finansowego” (lokalna data minus 6 h), a nie daty kalendarzowej.

---

## Konflikty wymagające decyzji (poza zakresem analizy kodu)

1. **Definicja tygodnia: A czy B.** Plan (OpenWiki, `finance-week`) wskazuje A. `definicje.md` i REZ-100 („zgodność z raportem tygodniowym”) wymagają, by licznik równał się raportowi (B). Jeśli zostaje A, trzeba później zmienić `raport_tygodniowy.py`, `definicje.md` i 2 testy raportu. Jeśli B, plan jest do korekty.
2. **Nazwa pola:** `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, fikstura e2e). To kontrakt addytywny, którego później nie da się zmienić bez łamania odbiorców.
3. **Kontrakt e2e:** `api-rooms.spec.ts` trzeba zaktualizować razem z REZ-101. To nie jest ukrywanie regresji, tylko świadome rozszerzenie kontraktu.
4. **Dostęp (reguła 9 REZ-100):** opisany w planie, bez związku z początkiem tygodnia.
