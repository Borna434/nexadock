# NexaDock – kratki vodič

Kratki obilazak za svakodnevno korištenje. [English version](USER-GUIDE.md).

## 1. Instalacija

1. Instaliraj [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
   ako ga nemaš.
2. Preuzmi `NexaDock-win-x64.zip` s
   [najnovijeg izdanja](https://github.com/Borna434/nexadock/releases/latest).
3. Raspakiraj ga u `%LOCALAPPDATA%\Programs\NexaDock` i pokreni `NexaDock.exe`.

Windows SmartScreen može upozoriti da je izdavač nepoznat jer NexaDock nije digitalno potpisan.
Odaberi **Više informacija › Svejedno pokreni**.

Pri prvom pokretanju prozor **Dobrodošlice** pita za jezik, rub i veličinu trake, zamjenu Windows
programske trake i pokretanje s Windowsima. Sve to možeš kasnije promijeniti.

## 2. Snalaženje

| Želiš… | Učini ovo |
| --- | --- |
| Otvoriti detalje widgeta | Klikni njegovu pločicu |
| Otvoriti Postavke | Desni klik na prazno mjesto trake › **Postavke** |
| Dodati ili ukloniti widgete | Desni klik na traku › **Widgeti…** |
| Promijeniti redoslijed | Povuci pločicu duž trake |
| Promijeniti redoslijed prikvačenih aplikacija | Povuci prikvačenu aplikaciju lijevo ili desno među ostalim prikvačenima |
| Premjestiti traku gore, dolje ili na drugi zaslon | Povuci traku za prazno mjesto |
| Prikvačiti aplikaciju | Desni klik na prazan dio trake › **Prikvači aplikaciju…**, upiši ime (npr. Discord) i Enter. Može i desni klik na pokrenutu aplikaciju › **Prikvači na traku**, ili povuci aplikaciju iz Start izbornika (ili prečac s radne površine) na traku |
| Vidjeti prozor prije prebacivanja | Zadrži pokazivač iznad pokrenute aplikacije |
| Pretraživati aplikacije i datoteke | **Alt+Space** |
| Povijest međuspremnika | **Win+Alt+V** |
| Promijeniti profil (Posao, Igre…) | Desni klik na traku › **Profil** |

U igri ili videu preko cijelog zaslona oba su prečaca isključena, pa tipke idu igri.

## 3. Pulse: kad traka traži pažnju

Pločica zasvijetli kad nešto treba tebe: slaba baterija, pun disk, zauzet procesor, sastanak za
10 minuta, gotov odbrojavač, nova verzija NexaDocka. Klikni pločicu koja svijetli ili Pulse kapsulu
da vidiš upozorenje i odbaciš ga.

## 4. Kalendari

Postavke › **Kalendari**: Google (vlastiti OAuth klijent), Outlook (besplatna registracija u
Microsoft Entri) i bilo koja iCal adresa. Koraci su u [README-u](../README.md#google-calendar-setup).
Događaji se vide u kartici Sata, u widgetu Sljedeće i kao Pulse prije sastanka.

## 5. Izgled

Postavke › **Izgled**: stil, veličina, prozirnost, razmak, odmak od ruba i smanjeno kretanje.
Bez Windows zamućenja NexaDock sam slika staklo: tvoju pozadinu, zamućenu, ispod nijanse.

## 6. Tipkovnica i čitači zaslona

Svaka pločica i aplikacija je gumb za Narrator, NVDA i Voice Access, s imenom i oznakom "treba
pažnju" kad svijetli.

## 7. Ažuriranja, sigurnosna kopija i pomoć

- **Ažuriranja:** Postavke › O aplikaciji › **Instaliraj i ponovno pokreni**. Postavke i podaci ostaju.
- **Sigurnosna kopija:** Postavke › O aplikaciji › **Izvezi postavke…** / **Uvezi postavke…**.
- **Nešto ne radi?** Postavke › O aplikaciji › **Kopiraj dijagnostički izvještaj** i zalijepi ga u
  [issue](https://github.com/Borna434/nexadock/issues).

## 8. Deinstalacija

Windows Postavke › **Aplikacije › Instalirane aplikacije › NexaDock › Deinstaliraj**. NexaDock pita
želiš li zadržati postavke, zadatke i bilješke. Windows programska traka se vraća.
