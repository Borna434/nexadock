# NexaDock (mapa Lumabar)

Windows 11 taskbar replacement s "liquid glass" izgledom, .NET 10 + WPF. Repo: github.com/Borna434/nexadock (**javan**, zato ovdje ne piši osobne podatke).
Pregled: `README.md`, arhitektura: `ARCHITECTURE.md`, plan: `ROADMAP.md`, upute: `docs/USER-GUIDE.md` i `docs/VODIC.md`.

## Cilj
Funkcionalna traka nalik Lumabaru, s vlastitim idejama, imenima i grafikom (ništa od Lumabarovog brandinga).
Na računalu se igraju igre, pa traka mora trošiti malo resursa (CPU, GPU, RAM).

## Kako radimo
- "Što dalje?" znači: uzmi sljedeće stavke s `ROADMAP.md`, predloži ih kratko i kreni.
- Kad je promjena gotova i radi (build + `tests/NexaDock.Tests` prolaze, provjereno na stvarnom zaslonu): podigni verziju u `Directory.Build.props`, commit, tag `vX.Y.Z`, push na main (`.github/workflows/release.yml` gradi release). **Ne pitaj** za commit, push ni objavu. Na kraju me jednom rečenicom podsjeti da instaliram update (Postavke › O aplikaciji).
- Code signing se ne plaća i ne radi.
- Imam više monitora: izgled mora biti isti na svim zaslonima. Provjeri screenshotom svakog zaslona.
- Screenshot trake: **samo** `tools\screenshot.ps1` (BitBlt s CAPTUREBLT). Computer-use screenshot i `CopyFromScreen` ne vide traku (layered prozor), pa izgleda kao da je nema. Computer-use koristi samo za klikove/povlačenje.
- UI tekstovi postoje na hrvatskom i engleskom. Provjeri oba.
