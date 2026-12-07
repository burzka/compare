<p align="center"><img src="logo.png" width="128" alt="logo"></p>

# Porównywarka plików binarnych

Prosta aplikacja dla Windows do porównywania dwóch plików binarnych bajt po bajcie.
Jeden plik `.exe`, bez instalacji i bez dodatkowych bibliotek — korzysta z .NET Framework 4.x,
który jest wbudowany w Windows 10 i 11.

## Funkcje

- Wybór plików przyciskiem **Przeglądaj…** albo przez przeciągnięcie ich na okno
  (dwa pliki naraz wypełniają oba pola), przycisk **Zamień A i B**.
- Wyraźny wynik: **Pliki są identyczne** albo **Pliki się różnią**, z rozmiarami plików,
  liczbą różnych bajtów, liczbą obszarów różnic i pozycją pierwszej różnicy.
- Lista obszarów różnic (pozycja hex i dziesiętnie, długość, typ: różne bajty /
  tylko w pliku A / tylko w pliku B) z nawigacją **Poprzednia / Następna**.
- Podgląd szesnastkowy i ASCII **całych obu plików** obok siebie, przewijanych razem:
  - różnice zaznaczone jasnym tłem,
  - bajt pod kursorem podświetlony w obu plikach, a na dole okna jego pozycja i wartości,
  - regulowany rozmiar czcionki (6–36 pt).
- Zapis raportu różnic do pliku `.txt`.
- Duże pliki (także wielogigabajtowe) są czytane fragmentami, z paskiem postępu
  i możliwością anulowania.

## Skróty klawiszowe

| Klawisz | Działanie |
|---|---|
| Enter | Porównaj |
| F3 / Shift+F3 | Następna / poprzednia różnica |
| Ctrl + kółko myszy | Zmiana rozmiaru czcionki podglądu |
| Strzałki, PgUp/PgDn, Home/End | Przewijanie podglądu (gdy jest aktywny) |

## Menu prawego przycisku myszy

W oknie programu zaznacz **Dodaj „Porównaj” do menu prawego przycisku myszy**.
Nie są potrzebne uprawnienia administratora (wpis trafia do `HKEY_CURRENT_USER`).
Odznaczenie pola usuwa pozycję z menu.

- **Dwa pliki naraz:** zaznacz oba w Eksploratorze, prawy przycisk → **Porównaj (BinCompare)**.
- **Pliki z różnych folderów:** prawy przycisk na pierwszym pliku → **Porównaj (BinCompare)**
  (zostanie zapamiętany jako plik A), potem to samo na drugim pliku.

W Windows 11 pozycja jest w menu **Pokaż więcej opcji** (albo pod Shift + F10).
Po przeniesieniu `BinCompare.exe` w inne miejsce zaznacz pole ponownie.

Z wiersza poleceń: `BinCompare.exe --register` / `BinCompare.exe --unregister`.

## Uruchamianie z wiersza poleceń

```
BinCompare.exe plik1.bin plik2.bin
```

Gdy podasz dwa pliki, porównanie uruchomi się automatycznie.

## Kompilacja

Wymagany jest tylko Windows z .NET Framework 4.x (kompilator `csc.exe` jest jego częścią).

Uruchom `build.bat` (dwuklik albo z konsoli). Powstanie `BinCompare.exe` w tym samym folderze.

Ręcznie, bez skryptu:

```
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:winexe -optimize -codepage:65001 -win32icon:app.ico -out:BinCompare.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll BinCompare.cs HexView.cs ShellMenu.cs
```

## Pliki

- `BinCompare.cs` — okno główne, logika porównywania i raport.
- `HexView.cs` — kontrolka podglądu szesnastkowego obu plików.
- `ShellMenu.cs` — pozycja w menu kontekstowym Eksploratora.
- `build.bat` — skrypt kompilacji.
- `logo.svg`, `logo.png`, `app.ico` — logo i ikona aplikacji.
- `tools/MakeLogo.cs` — generator `app.ico` i `logo.png` (rysuje to samo co `logo.svg`).
