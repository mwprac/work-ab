# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Wyznacz granice tygodnia przez `FinanceWeek.LocalDay(now, zone)` (zwraca `DateOnly`) i `FinanceWeek.Bounds(day, zone)` (zwraca lokalne `DateTime` z `Kind = Unspecified`). Gdy lokalny `now` jest przed poniedziałkiem 06:00, weź `Bounds(day.AddDays(-7), zone)`. Przelicz granice na UTC przez `TimeZoneInfo.ConvertTimeToUtc` i dopiero wtedy porównaj je z `starts_at_utc` (szczegóły i źródło reguły w `REZ-101.md`). Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
