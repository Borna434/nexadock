# NexaDock – kratki vodič

Kratki obilazak za svakodnevno korištenje. [English version](USER-GUIDE.md).

## 1. Instalacija

1. Instaliraj [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
   ako ga nemaš.
2. Preuzmi `NexaDock-win-x64.zip` s
   [najnovijeg izdanja](https://github.com/Borna434/nexadock/releases/latest).
3. Desni klik na preuzetu datoteku › **Izdvoji sve…**, pa pokreni `NexaDock.exe` iz raspakirane
   mape. Pokretanje iz same zip datoteke, bez raspakiravanja, ne radi.
4. NexaDock pita želiš li ga instalirati. Odaberi **Da**: dobije prečac u izborniku Start, pokrene se
   i dalje se sam ažurira. Preuzete datoteke nakon toga možeš obrisati.
   Ako odabereš **Ne**, radi iz raspakirane mape, bez ažuriranja.

**„Windows je zaštitio vaše računalo“?** NexaDock nema plaćeni certifikat za digitalni potpis, pa
Windows ne poznaje izdavača i SmartScreen može upozoriti, možda još jednom nakon instalacije. Ako je
preuzet s gornje poveznice, odaberi **Više informacija › Svejedno pokreni**. Na računalu s uključenom
značajkom **Smart App Control** Windows može blokirati NexaDock i bez te mogućnosti.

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
| Zatvoriti NexaDock | Desni klik na traku › **Zatvori NexaDock**, pa potvrdi. Ponovno ga pokreni iz izbornika Start |

U igri ili videu preko cijelog zaslona oba su prečaca isključena, pa tipke idu igri.

### CPU, GPU i memorija

Postavke › **Widgeti** (ili zupčanik u kartici widgeta) određuju što pločica prikazuje: procesor,
memoriju, grafičku karticu i njezinu temperaturu. Kartica uvijek prikazuje sve. Temperature procesora
namjerno nema: Windows je ne daje aplikacijama bez posebnog upravljačkog programa.

### AI potrošnja

Pokazuje koliko je tvoje AI pretplate potrošeno i kad se limit obnavlja. Koristi aplikacije u koje si već
prijavljen na ovom računalu: **Claude Code**, **Codex** (za ChatGPT), **GitHub Copilot**, **Cursor** i
**Grok**. Ako ih je više, klikni karticu usluge koju traka treba prikazivati.

Za ChatGPT instaliraj Codex i prijavi se svojim ChatGPT računom; widget pokazuje Codex limite tvoje
pretplate. Ako piše da je prijava istekla, jednom otvori Codex.

### Aplikacije u pozadini

Klikni **^** za ikone aplikacija koje rade u pozadini. Desni klik otvara naredbe same aplikacije u
izgledu NexaDocka. Nekoliko aplikacija ima izbornik koji se ne može pročitati; on se otvara kakav jest.

### Koji uređaji prikazuju bateriju

Dodaj **Baterije uređaja** u Postavke › Widgeti › **Upravljaj widgetima…**. Prepoznaje:

- svaki povezani Bluetooth uređaj uz koji Windows u **Bluetooth i uređaji** piše postotak
- Logitech bežične miševe, tipkovnice i slušalice koji podržavaju HID++ očitanje baterije
- Razer bežične miševe
- SteelSeries Arctis 1, 7, 7+, 7P, 7X, Nova 3, Nova 5, Nova 7 i Nova Pro Wireless
- HyperX Cloud II, Cloud III S, Cloud Alpha, Cloud Alpha 2 (bežične verzije) i Cloud Flight
- Corsair Void bežične slušalice
- AirPods 1–3, Pro i Pro 2; bežične kontrolere kompatibilne s Xboxom (otprilike)

Ostali uređaji s vlastitim USB prijemnikom trebaju kod za svaki model, a PlayStation kontroleri
Windowsu ne javljaju razinu.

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

Tekst i ikone prilagođavaju se onome što je iza trake: iznad bijelog prozora Liquid Glass prelazi na
tamni tekst čim se prozor smiri. Traka na svakom zaslonu prati svoju pozadinu.

Gumb za napajanje na lijevom kraju pita prije nego što isključi računalo. Pitanje se isključuje u
Postavke › **Položaj i ponašanje** › **Pitaj prije isključivanja računala**.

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
