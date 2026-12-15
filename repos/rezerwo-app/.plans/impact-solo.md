# REZ-101: analiza wpływu (rezerwo-app, rezerwo-e2e, rezerwo-reports)

Podstawa: `.plans/REZ-101-with-lsp.md`. Analiza wykonana samodzielnie, w jednym wątku, przez lekturę kodu (bez LSP, bez uruchamiania testów).
Ścieżki względem `repos/`.

## Podsumowanie

| # | Ustalenie | Repo | Waga |
|---|---|---|---|
| 1 | `api-rooms.spec.ts` sprawdza **dokładny** zestaw kluczy `GET /rooms` - nowe pole go złamie. | e2e | Blokujące (przy uruchomieniu z `REZERWO_API_URL`) |
| 2 | `definicje.md` wymaga nazwy pola `bookings_in_week`; plan używa `weekly_booking_count`. | reports / app | Wysoka - decyzja przed implementacją |
| 3 | `definicje.md` i `raport_tygodniowy.py` liczą tydzień od poniedziałku 00:00, plan (OpenWiki) od 06:00. REZ-100 zapowiada zgodność licznika z raportem. | reports / app | Wysoka - rozbieżność w poniedziałek 00:00-05:59 |
| 4 | `GET /rooms` jest bez `[Authorize]` i woła go aplikacja pracownika - licznik trafi do pracowników (reguła 9 REZ-100). | app (api, web) | Wysoka - otwarte w planie |
| 5 | Plan nie przewiduje testów DST ani testu formatu `starts_at_utc` (porównanie tekstowe). | app | Średnia - luki testowe |
| 6 | Nieużywane fixtures w e2e zakładają tydzień od 00:00 (i pole `bookings_in_week`). | e2e | Niska - pułapka na przyszłość |

## 1. rezerwo-app

### 1.1. API - miejsca wymagające zmian (zgodne z planem)

| Plik | Zmiana | Uwagi z weryfikacji |
|---|---|---|
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `TimeProvider` w konstruktorze; `JOIN offices` + `o.time_zone` w `List`; wyliczenie granic `FinanceWeek`; zapytanie zliczające. | Kolumny `id`, `name` są w obu tabelach - aliasy obowiązkowe. `RoomRow` to rekord pozycyjny (`file sealed record`) - kolejność kolumn w `SELECT` musi odpowiadać konstruktorowi. |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs` | Nowe pole w `Room`. | `Room` jest używany tylko przez `GET /rooms` (potwierdza plan). `Office`, `RoomRequest` bez zmian. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | Nowy plik testów HTTP. | Patrz 1.4. |

Zależności, które zmiana dotyka pośrednio (bez modyfikacji):

- `Program.cs:10` rejestruje `TimeProvider.System` jako singleton; `ApiFactory.cs:26-27` podmienia go na `FakeTimeProvider`. Kontroler jest transient, więc wstrzyknięcie działa bez zmian w DI.
- `api/lib/Rezerwo.Finance.Weeks.dll` - zewnętrzna biblioteka bez źródeł. Dziś używana tylko przez `Availability` (`LocalDay`, `FollowingMidnightUtc`). `Bounds` będzie miało pierwsze użycie - zachowanie opisane w planie jako „runtime”, nie widać go w kodzie. Test HTTP to jedyne zabezpieczenie przed zmianą semantyki DLL.
- `Db.cs:110-129` - handler `DateTimeOffset` zapisuje `value.UtcDateTime`; `Microsoft.Data.Sqlite` serializuje `DateTime` do tekstu `yyyy-MM-dd HH:mm:ss...`. `SqliteExtensions.InsertBooking` i `BookingService.CreateAsync` przekazują `DateTime` UTC, więc wszystkie rezerwacje zapisane przez aplikację mają ten sam format i porównanie tekstowe `starts_at_utc >= @start` jest poprawne. Wiersz zapisany w innym formacie (np. `2026-11-30T05:00:00Z` z ręcznego insertu lub narzędzia zewnętrznego) zostanie po cichu źle zaklasyfikowany: `'T'` > `' '`, więc w dniu granicy taki wiersz zawsze porówna się jako późniejszy.
- Indeks `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` (`001_init.up.sql:6`) pokrywa zapytanie zliczające po `room_id` + zakres `starts_at_utc`. `status` nie jest w indeksie - przy obecnych wolumenach bez znaczenia. Migracja nie jest potrzebna.
- Wymaganie 4 REZ-100 („stan nie starszy niż minuta”) jest spełnione automatycznie - licznik liczony przy każdym żądaniu, brak cache.

Definicje tygodnia, których **nie** należy używać (plan to wskazuje, potwierdzam w kodzie):

- `Rooms/OccupancyWindow.cs` - poniedziałek 00:00 lokalnie; test `OccupancyWindowTests.cs`.
- `Billing/BookingExportKey.cs` - `ISOWeek`, bez użyć.
- `Maintenance/OccupancyCacheKey.cs` - kolejna, czwarta definicja (tydzień liczony od epoki `2025-01-06`, czyli poniedziałek 00:00, bez strefy). Plan jej nie wymienia.

Uwaga architektoniczna (jednym zdaniem): w API są już cztery niezależne definicje „tygodnia” (`OccupancyWindow`, `BookingExportKey`, `OccupancyCacheKey`, a teraz `FinanceWeek` w kontrolerze), więc warto rozważyć jedną usługę domenową `OfficeWeek` za `TimeProvider`, zamiast liczyć granice w `RoomsController` - poza zakresem REZ-101, do decyzji.

### 1.2. Uwagi do kroków implementacji planu

- Krok 3: `TimeZoneInfo.FindSystemTimeZoneById` wołać raz na biuro (grupowanie po `office_id`/`time_zone`), nie raz na salę.
- Krok 5: dwa sensowne warianty - jedno zapytanie na biuro (plan) albo jedno zapytanie dla wszystkich sal z `CASE` po biurze. Przy 2 biurach różnica pomijalna; wariant „na biuro” jest czytelniejszy. Przy filtrze `officeId` liczyć tylko dla zwróconego biura.
- Krok 4 (korekta o tydzień): poprawne, bo `Bounds(poniedziałek)` zwraca ten poniedziałek 06:00. Warunek `now < startUtc` może wystąpić tylko w poniedziałek 00:00-05:59 lokalnie.
- DST: przejścia CET/CEST i WET/WEST następują w niedzielę ok. 01:00 UTC, więc poniedziałek 06:00 lokalnie nigdy nie jest godziną nieistniejącą ani niejednoznaczną. Tydzień zawierający zmianę czasu ma 167 lub 169 godzin - `ConvertTimeToUtc` liczy to poprawnie, ale plan tego nie testuje (patrz 1.4).

### 1.3. Web (`rezerwo-app/web`) - brak zmian w REZ-101, ale zależność istnieje

- `web/packages/api-client/src/index.ts:76` - `getRooms()` woła `GET /rooms` z nagłówkiem `X-User-Id` domyślnie `1` (pracownik). Korzystają z niego **obie** aplikacje: `apps/booking/components/BookingPage.tsx:50` (pracownik) i `apps/admin/components/AdminPage.tsx:20` (manager). Panel managera nie ma osobnej trasy do listy sal.
- `mapRoom` (`index.ts:51-53`) kopiuje tylko znane pola, więc dodatkowe pole w odpowiedzi jest ignorowane - zmiana addytywna nie łamie frontu ani testu `index.test.ts`.
- Konsekwencja dla przyszłego zadania „licznik w panelu managera”: trzeba będzie rozszerzyć `Room`/`ApiRoom`/`mapRoom`, `sampleRooms` (tryb mock) i `AdminPage.tsx` (nowa kolumna). Jeśli decyzja z punktu 1.5 przeniesie licznik na trasę administracyjną, panel managera będzie potrzebował nowej funkcji w `api-client`, a nie rozszerzenia `getRooms()`.
- `apps/admin/components/occupancy-caption.ts` - podpis zakresu tygodnia liczony od poniedziałku 00:00 (UTC). Gdy panel pokaże licznik, podpis będzie niezgodny z regułą finansową.

### 1.4. Luki w testach API (względem kryteriów akceptacji planu)

Kryteria planu są dobre (obie granice, 05:30 Warszawa vs Lizbona, poniedziałek 05:59, anulowane, zero, filtry, brak zmian w `availability`). Brakuje:

1. **DST** - brak przypadku z tygodniem, w którym zmienia się czas (np. zegar `2026-03-30T12:00:00Z`: Warszawa po zmianie na CEST, granica `2026-03-30T04:00:00Z`; tydzień `2026-03-23T05:00:00Z` - `2026-03-30T04:00:00Z` ma 167 h). To jedyne miejsce, w którym błędne użycie offsetu „z teraz” zamiast „z granicy” dałoby inny wynik.
2. **Lizbona przy granicy poniedziałku** - kryterium 05:59 jest tylko dla Warszawy. Brak przypadku, gdy w Warszawie jest już nowy tydzień, a w Lizbonie jeszcze stary (np. zegar `2026-11-30T05:30:00Z`: Warszawa 06:30 - nowy tydzień, Lizbona 05:30 - poprzedni). To sprawdza, że granice są wyliczane per biuro, a nie raz.
3. **Rezerwacja z poprzedniego/następnego tygodnia** - plan ma „zaczęła się przed tygodniem i nachodzi”, ale nie ma rezerwacji całkowicie w następnym tygodniu (powinna być pominięta przy zegarze z bieżącego).
4. **Sala nieaktywna** - `Bzura` (id 6) ma rezerwacje w seedzie; test powinien potwierdzić, że po zmianie zapytania (JOIN) dalej nie trafia do listy.
5. **Kształt odpowiedzi** - brak testu w API, który przypina pełny zestaw pól `GET /rooms`. Dziś robi to tylko e2e (opcjonalnie). Warto dodać asercję nazw pól w `WeeklyRoomCountTests` lub `HttpSmokeTests`, żeby regresja kontraktu była widoczna w `./check.sh api`.
6. **Brak testu jednostkowego wyliczania granic** - jeśli logika granic zostanie wydzielona z kontrolera (np. do statycznej metody), przypadki DST/granic tańsze są jako testy jednostkowe niż HTTP; HTTP wystarczy wtedy do 2-3 scenariuszy integracyjnych.
7. **Seed** - plan poprawnie każe `DELETE FROM bookings` po starcie hosta. Ryzyko: `HttpSmokeTests` i inne testy nie są tym dotknięte (osobna baza per `ApiFactory`), więc izolacja jest wystarczająca. Kolejność: najpierw `AdjustTime`, potem `CreateClient()`/`Services` (start hosta i seed), potem `DELETE` i inserty.

### 1.5. Otwarta decyzja: dostęp (reguła 9 REZ-100)

Plan to zgłasza; dopisuję fakty z kodu:

- `GET /rooms` nie ma `[Authorize]`; aplikacja pracownika woła go z `X-User-Id=1` (rola `employee`). Bez zmiany licznik zobaczy każdy pracownik.
- Warianty i ich koszt:
  - **Pole zależne od roli** w `GET /rooms` - kontrakt o zmiennym kształcie (pole raz jest, raz nie, albo `null`); utrudnia klientów i test kontraktu e2e (patrz 2.1). Najmniej korzystne dla rozszerzalności.
  - **Osobna trasa** pod `admin/` (np. w `AdminRoomsController` z `office_manager,admin` i filtrem po `office_id` managera, jak `AllowedOffice`) - stabilny kontrakt `GET /rooms`, zgodność z regułą 9, ale wymaga zmiany zakresu planu („nie zmieniaj odpowiedzi administracyjnych”) i przyszłego nowego wywołania w `api-client`.
  - **Świadome odstępstwo** - najmniej pracy, sprzeczne z epikiem.
- Rekomendacja: osobna trasa administracyjna, jeśli właściciel zadania potwierdzi. Wtedy `GET /rooms` i test `api-rooms.spec.ts` zostają bez zmian, a punkt 2.1 znika.

## 2. rezerwo-e2e

### 2.1. `tests/api-rooms.spec.ts` - złamie się

Test porównuje `Object.keys(room).sort()` z dokładną listą 7 pól. Dodanie `weekly_booking_count` (lub `bookings_in_week`) do `GET /rooms` spowoduje niepowodzenie projektu `api`.

- Test uruchamia się tylko z `REZERWO_API_URL` (`playwright.config.ts:23-25`), więc domyślne `npm test` i CI bez API **nie wykryją** regresji. To luka w procesie: kontrakt API jest pilnowany tylko przy ręcznym uruchomieniu.
- Wymagana zmiana (jeśli pole trafia do `GET /rooms`): dopisać nowe pole do oczekiwanej listy i sprawdzić, że jest liczbą całkowitą `>= 0`. Zgodnie z `rezerwo-e2e/AGENTS.md` repo nie implementuje zmian domenowych - aktualizacja testu jest dopuszczalna, bo zmienia się uzgodniony kontrakt, a nie ukrywa regresji. Zmienić w tym samym PR/cyklu co API.
- Plan REZ-101 nie wspomina tego pliku - należy go dopisać do listy zmian (`REZ-101-changes.md`).

### 2.2. `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` - bez wpływu

Działają w trybie mock (`sampleRooms`), nie wołają API. Nagłówki tabeli sal w panelu (`Sala`, `Pojemność`, `Stawka`, `Wyposażenie`) zmienią się dopiero w zadaniu UI - wtedy trzeba zaktualizować `toHaveText([...])`.

### 2.3. Nieużywane fixtures - ryzyko na przyszłość

Żaden spec nie importuje `tests/fixtures/*` ani `tests/support/booking-summary.ts`. Wszystkie zakładają tydzień od poniedziałku 00:00:

- `fixtures/occupancy-response.ts` - granica `2026-12-13T23:00:00Z` (północ w Warszawie) i pole `bookings_in_week`.
- `fixtures/admin-kpi.json` - `nextGroupAt: 2027-01-04T00:00:00+01:00`.
- `fixtures/finance-csv.ts`, `support/booking-summary.ts` (`ledgerBucket`) - poniedziałek 00:00, bez strefy biura.
- `fixtures/dashboard-calendar.ts` - `firstDayOfWeek: 1`, bez godziny.

Jeśli zadanie UI użyje ich jako danych oczekiwanych, utrwali regułę niezgodną z tygodniem finansowym. Zalecenie: nie używać ich dla licznika z REZ-101 albo poprawić granice na 06:00 lokalnie w momencie podłączenia.

### 2.4. Luki testowe e2e

- Brak scenariusza „manager widzi licznik, pracownik nie” (reguła 9) - do dodania w zadaniu UI / po decyzji 1.5.
- Brak testu kontraktu odpalanego automatycznie (patrz 2.1).

## 3. rezerwo-reports

Raport nie zależy od API (czyta SQLite bezpośrednio), więc REZ-101 **nie łamie** kodu ani testów `rezerwo-reports`. Wpływ jest definicyjny.

### 3.1. Konflikt definicji tygodnia

- `definicje.md` („Week”, „Bookings in a week”) i `raport_tygodniowy.py:20-25` (`_week_bounds`): poniedziałek 00:00 - następny poniedziałek 00:00 w strefie biura.
- Plan (OpenWiki `finance-week`): poniedziałek 06:00 - następny poniedziałek 06:00.
- REZ-100, Story 1: „Licznik i raport tygodniowy pokazują tę samą liczbę rezerwacji dla tej samej sali i tego samego tygodnia. Definicje: `definicje.md`”.
- Praktyczny skutek:
  - Rezerwacje utworzone przez API zaczynają się 08:00-20:00 lokalnie (złota reguła 3), więc **dla tego samego tygodnia** liczby będą równe dla danych zgodnych z regułami.
  - Różnica pojawia się w oknie poniedziałek 00:00-05:59 lokalnie: raport (`now` bez `--tydzien`) pokazuje już nowy tydzień, API jeszcze poprzedni. W tych godzinach licznik i raport pokażą różne liczby dla „bieżącego tygodnia”.
  - Dane spoza reguły 3 (import, ręczny insert) między 00:00 a 06:00 w poniedziałek trafią do różnych tygodni w API i w raporcie.
- `tests/test_raport.py::test_report_shows_new_week_at_0030_on_monday_office_time` i `test_boundary_and_dst_week_end_are_local_boundaries` wprost utrwalają regułę 00:00. Zmiana raportu na tydzień finansowy wymagałaby zmiany tych testów - to zmiana reguły, nie ukrywanie regresji, ale wymaga decyzji właściciela definicji.
- Decyzja do podjęcia (poza REZ-101, ale przed „zgodnością z raportem” w REZ-100): czy `definicje.md` przechodzi na tydzień finansowy, czy licznik w API ma różnić się od raportu w poniedziałek rano. Źródło polityki to OpenWiki; `definicje.md` jest z nią dziś niezgodne.

### 3.2. Konflikt nazwy pola

- `definicje.md:23`: systemy udostępniające metrykę (w tym API) nazywają pole `bookings_in_week`.
- Plan i `REZ-101-changes.md`: `weekly_booking_count`.
- `rezerwo-e2e/tests/fixtures/occupancy-response.ts` też używa `bookings_in_week`.
- Zalecenie: przed implementacją ustalić nazwę. Zmiana nazwy po wydaniu kontraktu jest łamiąca dla klientów, a dodanie aliasu później to dług. Jeśli definicja tygodnia w API będzie inna niż w `definicje.md`, użycie tej samej nazwy `bookings_in_week` sugerowałoby równoważność, której nie ma - to argument za ujednoliceniem definicji razem z nazwą, nie osobno.

### 3.3. Inne definicje tygodnia w reports (informacyjnie)

`sql/manager_digest.sql` (poniedziałek 00:00), `sql/room_history.sql` (`%W`, tydzień od poniedziałku), `sql/office_utilization.sql` (`date_trunc('week', ...)`, składnia Postgres - nie działa w SQLite), `exports/finance_partition.py` (epoka `2025-01-06`, bez strefy), `exports/rolling_activity.py` (ostatnie 7 dni kroczące). Żadna nie jest tygodniem finansowym. Nie dotyczy REZ-101, ale każda z nich może zostać błędnie wskazana jako „źródło prawdy” przy zadaniu o zgodności.

### 3.4. Luki testowe reports

- Brak testu na zgodność wyniku raportu z API (np. wspólny zestaw przypadków granicznych). Przy dwóch implementacjach w dwóch językach to jedyny sposób, żeby wymaganie „ta sama liczba” było weryfikowalne. Propozycja: wspólna tabela przypadków (zegar, rezerwacje, oczekiwane liczniki) jako dokument lub plik danych, użyta w `test_raport.py` i `WeeklyRoomCountTests.cs`.
- `test_raport.py` zapisuje `starts_at_utc` w formacie `...T...Z`, a aplikacja zapisuje `yyyy-MM-dd HH:mm:ss`. Raport parsuje oba (`_utc`), więc działa, ale testy nie pokrywają formatu produkcyjnego.

## 4. Lista zmian do dopisania do planu

| Gdzie | Co | Warunek |
|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts` | Dodać nowe pole do oczekiwanych kluczy, sprawdzić typ. | Jeśli licznik trafia do `GET /rooms`. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | Dodać przypadki: DST, Lizbona przy granicy poniedziałku, rezerwacja z następnego tygodnia, sala nieaktywna, przypięcie zestawu pól. | Zawsze. |
| `rezerwo-app/.plans/REZ-101-changes.md` | Uzupełnić o plik e2e i rozstrzygniętą nazwę pola. | Zawsze. |
| `rezerwo-reports/definicje.md` (+ raport i testy) | Uzgodnić definicję tygodnia i nazwę pola z OpenWiki. | Decyzja właściciela; osobne zadanie (zgodność z raportem w REZ-100). |

## 5. Pytania do właściciela zadania

1. Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`)?
2. Dostęp (reguła 9): pole w `GET /rooms`, pole zależne od roli, czy osobna trasa administracyjna?
3. Czy `definicje.md` i raport tygodniowy przechodzą na tydzień finansowy (poniedziałek 06:00)? Jeśli nie - czy rozbieżność w poniedziałek 00:00-05:59 jest akceptowana?
4. Czy test kontraktu `api-rooms.spec.ts` ma być uruchamiany automatycznie (CI z API), skoro to jedyne miejsce przypinające kształt `GET /rooms`?
