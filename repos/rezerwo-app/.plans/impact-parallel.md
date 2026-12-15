# REZ-101: mapa wpływu (analiza równoległa)

Źródło: `.plans/REZ-101-with-lsp.md`. Trzech podagentów analizowało równolegle (tylko odczyt) po jednym projekcie: `rezerwo-app`, `rezerwo-e2e`, `rezerwo-reports`. Poprzedniej analizy wpływu nie czytano.
Oznaczenia: **[Z]** zweryfikowane w kodzie, **[P]** przypuszczenie. Punkty oznaczone (✔) zostały dodatkowo potwierdzone przy scalaniu.

## 1. Decyzje blokujące (przed implementacją)

| # | Problem | Dowód | Opcje |
|---|---|---|---|
| D1 | **Definicja tygodnia jest sprzeczna z raportem.** REZ-100 wymaga, żeby licznik zgadzał się z raportem tygodniowym. Raport liczy od poniedziałku 00:00, a plan (OpenWiki, tydzień finansowy) od poniedziałku 06:00. | `tickets/REZ-100.md:34` (✔), `rezerwo-reports/definicje.md:3,7,11` (✔), `raport_tygodniowy.py:20-25` [Z] | a) wyrównać raporty do tygodnia finansowego; b) API liczy od poniedziałku 00:00 (sprzeczne z OpenWiki); c) dwie odrębne metryki o różnych nazwach, opisane w `definicje.md` |
| D2 | **Nazwa pola.** `definicje.md` wymaga `bookings_in_week` w API i eksportach, a plan używa `weekly_booking_count`. | `definicje.md:23` (✔), plan „Zakres” | Zależy od D1. Przy opcji c) różne nazwy są wręcz pożądane. |
| D3 | **Dostęp do licznika (reguła 9 REZ-100).** `GET /rooms` jest bez `[Authorize]`, a README opisuje je jako „Anyone”. | `RoomsController` [Z], `README.md:109` [Z], `tickets/REZ-100.md:52` [Z] | osobna trasa admin z kontrolą biura; `int?` z `null` dla ról bez uprawnień; świadome odstępstwo. Każda opcja zmienia kontrakt e2e (pole raz jest, raz go nie ma). |
| D4 | **Zachowanie przy nieznanej lub pustej strefie** w `offices.time_zone`. `FindSystemTimeZoneById` rzuca wyjątek, co daje 500 dla całej listy (w `Availability` błąd dotyczy tylko jednej sali). | `001_init.up.sql:1` (brak CHECK) [Z] | 500 / pominięcie biura / licznik 0 + log |

## 2. Graf zależności

```
OpenWiki finance-week ──► plan REZ-101 ──► rezerwo-app/api  GET /rooms (Room.weekly_booking_count)
                                              │   ├─ FinanceWeek (lib/Rezerwo.Finance.Weeks.dll)
                                              │   ├─ TimeProvider (Program.cs:10, ApiFactory Clock)
                                              │   └─ offices.time_zone, bookings(starts_at_utc TEXT, status)
                                              │
                    ┌─────────────────────────┼──────────────────────────────┐
                    ▼                         ▼                              ▼
   rezerwo-app/web api-client      rezerwo-e2e api-rooms.spec.ts     rezerwo-reports
   (mapRoom ignoruje nowe pole)    (dokładny zestaw kluczy -> pęka)   (brak zależności w kodzie:
                                                                       czyta SQLite bezpośrednio;
                                                                       zależność biznesowa przez
                                                                       REZ-100:34 i definicje.md)
```

Konkurencyjne definicje tygodnia w ekosystemie. Żadna z nich nie jest tygodniem finansowym:

| Miejsce | Definicja |
|---|---|
| `api` `OccupancyWindow.ForOffice` | pon 00:00 lokalnie |
| `api` `BookingExportKey.Build` | ISO week |
| `reports` `raport_tygodniowy.py`, `definicje.md`, `sql/manager_digest.sql`, `sql/office_utilization.sql` | pon 00:00 lokalnie per biuro |
| `reports` `sql/room_history.sql:3` | `strftime('%W')` (nie ISO, dzieli tydzień na przełomie roku) |
| `reports` `exports/finance_partition.py:4-9` | bloki 7-dniowe od 2025-01-06, bez godziny i strefy (nazwa myląca) |
| `e2e` `support/booking-summary.ts`, `fixtures/occupancy-response.ts`, `fixtures/admin-kpi.json` (nieużywane) | pon 00:00 UTC lub Warszawa, pole `bookings_in_week` |

## 3. Miejsca wymagające zmian

### rezerwo-app (API)
Objęte planem [Z]:
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11`: pole `int weekly_booking_count`, najlepiej na końcu rekordu.
- `RoomsController.cs:11`: konstruktor `(Db db, TimeProvider time)`. Kontroler tworzy tylko DI, testy go nie konstruują, więc zmiana jest bezpieczna.
- `RoomsController.cs:20-23`: `JOIN offices`, aliasy kolumn, `o.time_zone`.
- `RoomsController.cs:35-43`: ustawianie licznika.
- `RoomsController.cs:78-86`: `RoomRow` z `time_zone` w kolejności kolumn z `SELECT`.
- Nowy plik `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`.

Pominięte w planie:
- Kontrola dostępu (D3).
- `README.md:105-113`: opis pola i reguł dostępu.
- Zapytanie zliczające: jedno `GROUP BY room_id` na biuro (granice per biuro jako parametry), a nie zapytanie per sala (ryzyko N+1).
- Opcjonalnie: wspólny pomocnik rozwiązywania strefy z `Availability`; indeks `bookings(room_id, status, starts_at_utc)`. Przy obecnej skali indeks jest zbędny [P]. Migracja wymaga pary up/down.
- Opcjonalnie: wpis w `context/foundation/lessons.md` o trzech definicjach tygodnia w API.

### rezerwo-app (web)
- `web/packages/api-client/src/index.ts:48,51-53` (`ApiRoom`, `mapRoom`): nowe pole jest dziś po cichu odrzucane, więc nic nie pęknie. Trzeba jawnie zdecydować, czy typ rozszerzyć teraz, czy w zadaniu UI (`web/AGENTS.md`: typy klienta w `api-client`).
- **Błąd istniejący wcześniej** [Z w kodzie, P że test pada]: `mapRoom` czyta `raw.officeId`, a API zwraca `office_id`. W trybie `api` biuro wychodzi jako `"1"` zamiast nazwy, więc filtry w `AdminPage` i `BookingPage` nie działają. `index.test.ts:14,20` oczekuje `"Warszawa"`. To nie regresja z REZ-101, ale blokuje następne zadanie (UI) i e2e na prawdziwym API.

### rezerwo-e2e
- `tests/api-rooms.spec.ts:14-22` (✔): asercja dokładnego zestawu kluczy **pęknie**. Trzeba dopisać `weekly_booking_count` (między `name` a `office_id`) i sprawdzić, że wartość to liczba całkowita ≥ 0. Zrobić to w tym samym PR co API.
- `README.md` (sekcja „API contract”): wspomnieć o nowym polu (po angielsku).
- `booking.spec.ts`, `admin-rooms.spec.ts`: bez zmian, bo działają w trybie mock. Kolumna z licznikiem w UI w przyszłości złamie `admin-rooms.spec.ts:11-16`.
- Nieużywane fixtures i helpery z innym tygodniem: nie używać ich przy REZ-101. Logika domenowa nie należy do e2e (`AGENTS.md`).

### rezerwo-reports (tylko przy opcji D1-a)
- `definicje.md:5-11,21-23`: nowa definicja tygodnia i nazwa pola.
- `raport_tygodniowy.py:20-25` (`_week_bounds`): godzina 06:00 zamiast `time.min`.
- `raport_tygodniowy.py:63`: poniedziałek przed 06:00 należy do poprzedniego tygodnia.
- `raport_tygodniowy.py:87-93`: semantyka `--tydzien`.
- `README.md:15-17`.
- `sql/manager_digest.sql`: liczy dniami lokalnymi, więc nie wyrazi granicy 06:00. Trzeba liczyć z `bookings.starts_at_utc`.
- `sql/office_utilization.sql`: składnia PostgreSQL, sprzeczna z `AGENTS.md:3`. Do tego [P] możliwy błąd kierunku `AT TIME ZONE`.
- `exports/finance_partition.py`: zmiana granicy przesuwa partycje i łamie `tests/test_export_contract.py:6-8`.

## 4. Gdzie API i raport dadzą różne liczby (przy obecnym stanie)

| Przypadek | Raport (pon 00:00) | API (pon 06:00) |
|---|---|---|
| Rezerwacja w poniedziałek 00:00-05:59 lokalnie | bieżący tydzień | poprzedni tydzień |
| Rezerwacja w następny poniedziałek 00:00-05:59 | nie liczy | liczy |
| Zapytanie w poniedziałek 00:00-05:59 | nowy tydzień | poprzedni tydzień, inny zbiór rezerwacji |
| `2026-11-30T05:30Z`, Lizbona (05:30 WET) | liczy | nie liczy |
| Filtry `officeId` i `equipment` w API | n/d | suma zgodna tylko bez filtrów |
| Anulowane, nachodzące, przeszłe, sala bez rezerwacji = 0 | zgodne | zgodne |
| DST | zgodne, bo obie strony korzystają z bazy stref; zmiana czasu w niedzielę | |

## 5. Ryzyka przekrojowe

- **Porównywanie tekstowe `starts_at_utc` (TEXT).** Aplikacja zapisuje datę ze spacją [P: format Microsoft.Data.Sqlite], więc każdy literał ISO z `T` lub `Z` (w testach, ręcznie, w DbAdmin) porówna się błędnie. Granice zawsze przekazywać jako parametry `DateTime` UTC. Raport parsuje kilka formatów w Pythonie, więc przy niejednolitych danych obie strony mogą się rozjechać.
- **DST.** Tydzień ze zmianą czasu ma 167 lub 169 godzin. Koniec tygodnia trzeba liczyć przez `ConvertTimeToUtc`, a nie jako `start + 7 dni`.
- **Strefy w obrazie lub CI.** Brak ICU lub tzdata albo `InvariantGlobalization=true` daje `TimeZoneNotFoundException` [P]. Dziś w repo nie ma Dockerfile, a `InvariantGlobalization` nie jest ustawione [Z].
- **Determinizm e2e.** API w e2e działa na prawdziwym zegarze, a seed uruchamia się tylko przy pustej bazie (`SqliteExtensions.cs:11-12`) [Z]. Dokładnych wartości licznika nie da się więc sprawdzać w e2e, tylko kształt i typ.
- **CI nie pilnuje kontraktu.** Projekt `api` w Playwright działa tylko z `REZERWO_API_URL`, a `rooms-ci.yml:48` jej nie ustawia [Z]. Pęknięcie `api-rooms.spec.ts` nie wyjdzie w PR.

## 6. Luki w testach

### API (`WeeklyRoomCountTests.cs`): brakuje w kryteriach akceptacji planu
- Tydzień ze zmianą czasu, marzec i październik 2026, Warszawa i Lizbona, z rezerwacją dokładnie na granicy końcowej. Wartości UTC [P] potwierdzić w teście: marzec `2026-03-23T05:00Z`-`2026-03-30T04:00Z`, październik `2026-10-19T04:00Z`-`2026-10-26T05:00Z`.
- Ten sam `now`, przy którym Warszawa jest już w nowym tygodniu, a Lizbona jeszcze nie (np. `2026-11-30T05:30Z`).
- Rezerwacja zaczęta w bieżącym tygodniu i kończąca się w następnym jest liczona. Plan opisuje tylko przypadek odwrotny.
- Nieznana lub pusta strefa: zachowanie według D4.
- Filtry razem z licznikiem: `officeId=2` (tylko Lizbona, liczona w strefie Lizbony), `equipment` w innej wielkości liter, nieistniejące `officeId` daje pustą listę.
- Sala nieaktywna (id 6) z rezerwacjami nie pojawia się na liście.
- Statusy inne niż `confirmed`/`cancelled` (przyszły status „czeka na akceptację” z REZ-100).
- Rezerwacja zapisana przez `BookingService` (handler `DateTimeOffset`) liczona tak samo jak wiersz zapisany bezpośrednio.
- `Clock.Advance` przez granicę tygodnia na tym samym hoście: brak cache, świeżość ≤ 1 min (REZ-100 wym. 4).
- Testy ról po decyzji D3.

### Web
- Mapowanie `office_id` w `mapRoom` (błąd istniejący wcześniej) oraz mapowanie nowego pola, jeśli typ zostanie rozszerzony.

### E2E (tylko asercje niezależne od daty)
- Kontrakt: dokładny zestaw kluczy z nowym polem, liczba całkowita ≥ 0.
- Pole obecne przy filtrach `officeId` i `equipment`.
- Pole nieobecne w `GET /rooms/{id}/availability`.
- Opcjonalnie: osobny job CI z API na czystej bazie i `REZERWO_API_URL` (zmiana CI wymaga zgody).
- Semantyka granic należy do testów API (`FakeTimeProvider`), nie do e2e.

### Reports (pytest)
- Dziś: tylko Warszawa, DST tylko w marcu, granica pon 00:00 zakodowana wprost (`tests/test_raport.py:43-54,65-70`). Przy D1-a te testy trzeba przepisać.
- Brakuje: Lizbony, października, nieaktywnej sali, innych statusów, różnych formatów `starts_at_utc`, jakichkolwiek testów `sql/*.sql` i `rolling_activity`.
- Propozycja: wspólne „złote” przypadki dla API i raportu (granice z planu dla `2026-11-30T12:00Z` i `04:59Z`, rezerwacja `05:30Z` w Warszawie kontra Lizbonie), żeby zgodność z REZ-100:34 była sprawdzana tymi samymi danymi po obu stronach.

## 7. Rekomendowana kolejność

1. Rozstrzygnąć D1-D4 z właścicielem zadania. D1 i D3 zmieniają kontrakt pola.
2. API i testy API, razem z aktualizacją `api-rooms.spec.ts` w tym samym PR.
3. Jeśli D1-a: osobne zadanie dla `rezerwo-reports` z wyrównaniem i wspólnymi przypadkami testowymi.
4. Osobny bug: `mapRoom` i `office_id` w `web/packages/api-client`.
