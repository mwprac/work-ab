# REZ-101: Ustalenia

## Decisions

- Licznik tygodniowy jest dostępny tylko na trasie `GET /admin/rooms/weekly-counts` w `AdminRoomsController` (wariant 1, decyzja właściciela zadania). Uzasadnienie: reguła 9 REZ-100 ogranicza dostęp do liczników do office managera biura sali i administratora, także przez API, a `GET /rooms` nie ma `[Authorize]` i korzysta z niego aplikacja pracownika.
- `GET /rooms` i typ `Room` pozostają bez zmian, co zachowuje kontrakt sprawdzany przez `../rezerwo-e2e/tests/api-rooms.spec.ts`.
- Logika tygodnia finansowego jest w serwisie `WeeklyBookingCounter` (wstrzykiwany `TimeProvider`), nie w kontrolerze.
- Tydzień finansowy: od poniedziałku 06:00 do następnego poniedziałku 06:00 czasu lokalnego biura; rezerwacja należy do tygodnia według `starts_at_utc`; liczą się tylko rezerwacje `confirmed` (OpenWiki, `finance-week`).

## Acceptance criteria (refined)

- Odpowiedź: tablica `{ "room_id", "office_id", "weekly_booking_count" }` dla aktywnych sal, posortowana po `room_id`; sala bez rezerwacji ma `0`.
- Office manager widzi tylko sale swojego biura; z `officeId` innego biura dostaje 403.
- Administrator widzi sale wszystkich biur; `officeId` filtruje wynik.
- Pracownik dostaje 403; brak lub nieznany użytkownik dostaje 401, jak na innych trasach `/admin/rooms`.
- Granice tygodnia, poniedziałek przed 06:00, rezerwacje nachodzące i anulowane zgodnie z `.plans/REZ-101-with-lsp.md`.
- `GET /rooms` nie zawiera `weekly_booking_count`.

## Out of scope

- Pokazanie licznika w panelu office managera (osobne zadanie).
- Filtr `equipment` na nowej trasie.
- Wyniki dla innych tygodni, wykresy i eksport.
- Zgodność z raportem tygodniowym w `rezerwo-reports` (osobne zadanie w story 1).

## Assumptions

- Biuro office managera pochodzi z claimu `office_id`, tak jak w `AllowedOffice`; manager bez tego claimu dostaje 403.
- Nazwy pól odpowiedzi są w snake_case, jak w pozostałych odpowiedziach `Rooms`.
