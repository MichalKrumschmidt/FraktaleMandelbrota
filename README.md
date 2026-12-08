# Fraktale metodą Mandelbrota

Aplikacja desktopowa Windows x64 z podglądem fraktala, zapisem BMP oraz porównaniem równoważnych bibliotek C# SIMD i assemblera x64 AVX2.

## Wymagania środowiska

- Windows x64 i procesor z AVX2, aby uruchomić bibliotekę ASM.
- Visual Studio 2022 z komponentem **MSVC C++ x64/x86** (zawiera `ml64.exe`) albo Build Tools for Visual Studio.
- .NET 8 SDK do budowania i .NET 8 Desktop Runtime do uruchomienia aplikacji.

## Budowanie i uruchamianie

W PowerShellu, w katalogu repozytorium:

```powershell
.
\build.ps1
```

Otwórz `Mandelbrot.slnx` w Visual Studio 2022 i uruchamiaj przez F5; `Mandelbrot.App` jest w nim oznaczony jako domyślny projekt startowy. Skorygowana konfiguracja `Mandelbrot.sln` również pozostaje dostępna; jeśli Visual Studio nadal nie wybierze profilu startowego, kliknij prawym przyciskiem `Mandelbrot.App` w Solution Explorer i wybierz **Set as Startup Project**. Skrypt `build.ps1` buduje aplikację w x64 i wyszukuje narzędzia MASM. Pliki trafiają do `src/Mandelbrot.App/bin/Release/net8.0-windows/win-x64/`; uruchom `Mandelbrot.App.exe`.

Jeżeli Visual Studio zgłosi, że projekt `Mandelbrot.Core` typu Class Library nie może być uruchomiony, bieżącym projektem startowym jest biblioteka. W Solution Explorer kliknij prawym przyciskiem `Mandelbrot.App` (nie `Mandelbrot.Core`) i wybierz **Set as Startup Project**, po czym naciśnij F5.

## Sterowanie

- Wybór biblioteki C# SIMD lub ASM x64 AVX2.
- Rozdzielczość BMP, limit iteracji (domyślnie 50), gradient albo pięć jednolitych przedziałów kolorów (co 20% limitu iteracji), kolor wnętrza zbioru.
- Liczba wątków od 1 do 64. Wartość początkowa jest wykrywana z liczby procesorów logicznych.
- Pasek postępu oraz możliwość przerwania renderowania i benchmarku.
- Ostatni czas i średnia pięciu ostatnich renderów danej biblioteki.
- Eksport obrazu do BMP.

## Pomiar wydajności

Gradient przechodzi płynnie między wybranymi kolorami, rozkładając je logarytmicznie dla lepszej widoczności niskich wartości iteracji. Alternatywny tryb przypisuje osobny jednolity kolor do przedziałów 0–20%, 20–40%, 40–60%, 60–80% i 80–100% limitu; punkty nierozdzielone do limitu zachowują kolor wnętrza.

Benchmark obejmuje trzy obrazy: 320×240 przy 120 iteracjach, 640×480 przy 200 iteracjach i 960×720 przy 280 iteracjach. Dla każdej biblioteki i zestawu uruchamia konfiguracje 1, 2, 4, 8, 16, 32 i 64 wątki. Każda konfiguracja ma jedną niemierzoną rozgrzewkę i pięć mierzonych wywołań; tabela pokazuje ich średnią. Pod tabelą wyświetlane są średnie dla każdego zestawu oraz łączna średnia dla C# i ASM, uśrednione po wszystkich konfiguracjach wątków. Etykiety zestawów pokazują rozdzielczość i limit iteracji zamiast nazw mały/średni/duży. Czas obejmuje obliczenia oraz utworzenie bufora kolorów.

## Implementacja

- `Mandelbrot.Core` zawiera implementację C# z wektorami `System.Numerics.Vector<double>` oraz równoległym podziałem obrazu na wiersze.
- `native/MandelbrotAsm.asm` eksportuje tę samą funkcję wiersza obrazu; cztery punkty zespolone są obliczane równolegle instrukcjami AVX2.
- Obie implementacje od razu klasyfikują punkty spoza promienia 2 oraz pomijają iteracje dla punktów w głównej kardioidzie i głównym bulbie okresu 2.
- Kolory gradientu są przygotowywane raz na render, a wygładzanie używa równoważnego wzoru bez pierwiastka kwadratowego.
- Obie biblioteki wyznaczają liczbę iteracji i końcową wartość `|z|²`. Wspólna paleta przelicza te dane na piksele BMP, dzięki czemu porównanie dotyczy tej samej pracy.
- Biblioteka ASM jest budowana jako natywna biblioteka DLL x64 i ładowana z katalogu aplikacji. Gdy AVX2 lub DLL nie jest dostępne, aplikacja nadal może działać z biblioteką C#.
