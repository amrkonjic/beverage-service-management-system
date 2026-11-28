
# Architecture and domain decisions

## Confirmed decisions

### 1. Modular monolith
The backend starts as one ASP.NET Core Web API application.

### 2. Table session lifecycle
A table session is created when the first valid order is submitted.
It is manually closed by staff after payment has been confirmed.

### 3. Order delivery
Both the checkmark and X indicate successful physical delivery.
The X additionally flags the order for manager intervention.

### 4. Bar workflow
Bar preparation and communication are outside the first version.

### 5. Pristup gosta i sesija stola (2026-11-27)
QR kod sadrži neprozirni identifikator stola. Njegovo skeniranje ne stvara sesiju, nego izdaje kratkotrajni potpisani token s `tableId` i vremenom izdavanja prema satu poslužitelja. Token potvrđuje da je QR kod stola skeniran, ali sam po sebi ne potvrđuje da postoji aktivna sesija. Gost nema korisnički račun; pristup gostu omogućuju isključivo tokeni stola.

Prva valjana narudžba atomarno stvara sesiju. Baza jamči najviše jednu aktivnu sesiju po stolu parcijalnim jedinstvenim indeksom. Ako istodobno stignu prve narudžbe, narudžba zahtjeva koji izgubi utrku dodaje se sesiji koju je stvorio pobjednički zahtjev. Nakon prve narudžbe gost dobiva token vezan uz sesiju; svaka sljedeća narudžba provjerava u bazi da je sesija `Active`. Valjanost sesije određuje stanje u bazi, a ne istek tokena. Token izdan prije zatvaranja prethodne sesije stola odbacuje se usporedbom vremena izdavanja s vremenom zatvaranja, koristeći vrijeme poslužitelja.

Prihvaćeni rizici: više grupa koje istodobno koriste isti stol dijeli njegovu aktivnu sesiju; statični QR kod omogućuje naručivanje izvan restorana; gost čija je sesija zatvorena može ponovno skenirati QR kod i prvom narudžbom otvoriti novu sesiju, koju konobar vidi.

**Obrazloženje:** stanje sesije u bazi ostaje mjerodavno, a vezanje pristupa uz stol i sesiju omogućuje poništavanje starog pristupa nakon zatvaranja.

### 6. Dodjela stolova i vidljivost narudžbi (2026-11-27)
Na početku rada voditelj raspodjeljuje sve stolove među konobarima i unosi raspored u sustav. U MVP-u je svaki stol dodijeljen točno jednom konobaru; ne uvode se grupe stolova ni posebni entiteti za smjene. Stolovi se dodjeljuju i kada neki dio restorana ne radi.

Konobar vidi samo narudžbe svojih stolova, a voditelj vidi sve narudžbe. Backend provodi ograničenja vidljivosti i ovlasti; filtriranje u korisničkom sučelju nije dovoljno. Ako konobar postane nedostupan, njegove narudžbe vidi samo voditelj dok ne preraspodijeli stolove. Prihvaćen je rizik da drugi konobari do tada ne vide te narudžbe.

**Obrazloženje:** dodjela stola određuje jasnu odgovornost i pristup narudžbama, uz voditelja kao nadzornu ulogu.

### 7. Zaključavanje rasporeda (2026-11-27)
Voditelj može zaključati raspored tek kada je svakom stolu dodijeljen konobar. Ako dodjela nedostaje, zaključavanje se odbija uz poruku koja navodi stol, primjerice: „Stolu br. X nije dodijeljen konobar”. Zaključavanje bilježi voditelja koji je potvrdio raspored i vrijeme potvrde.

Nakon zaključavanja voditelj ne može ukloniti dodjelu stola, ali ga može prebaciti drugom konobaru. Zaključavanje ne sprječava naknadne preraspodjele; svaka se bilježi u povijesti. Dodjela je zapis konobar–stol s vremenom početka i završetka, a baza jamči najviše jednu aktivnu dodjelu po stolu.

**Obrazloženje:** potpuno dodijeljen i zabilježen raspored osigurava odgovornost za svaki stol, a preraspodjela omogućuje prilagodbu rada bez gubitka povijesti.

### 8. Preuzimanje narudžbi i preraspodjela stolova (2026-11-27)
Narudžbu smije preuzeti samo konobar koji je zadužen za njezin stol. Sustav bilježi konobara koji je preuzeo narudžbu. Voditelj ne preuzima narudžbe; u gužvi ili kod problema može preraspodijeliti stolove.

Odgovornost prati stol. Pri preraspodjeli novi konobar preuzima i sve neisporučene narudžbe tog stola, a povijest bilježi tko je što preuzeo.

**Obrazloženje:** povezivanje obrade narudžbe s odgovornošću za stol sprječava preuzimanje izvan dodjele i čuva kontinuitet pri preraspodjeli.

### 9. Intervencije i zatvaranje sesije (2026-11-27)
Narudžba označena X već je isporučena, ali zahtijeva obradu voditelja prije naplate. Voditelj označava intervenciju riješenom uz obveznu kratku napomenu; MVP ne obrađuje povrat novca, račun ni plaćanje, a napomena se čuva uz narudžbu.

Sesiju nije moguće zatvoriti dok postoje neriješene intervencije povezane s njom. Zatvoriti je smije konobar zadužen za stol ili voditelj. Zatvaranje bilježi da je osoblje potvrdilo naplatu; aplikacija ne obrađuje samu naplatu.

**Obrazloženje:** intervenciju treba riješiti prije završetka sesije, uz evidenciju odluke; zatvaranje je ograničeno na odgovorno osoblje.

### 10. Zaštita od ponovljenog slanja narudžbe (2026-11-27)
Sučelje onemogućuje ponovljeno slanje dok je zahtjev u tijeku. Backend podržava idempotency ključ po zahtjevu: ponovljeni zahtjev s istim ključem vraća rezultat prvog slanja umjesto stvaranja dodatne narudžbe.

**Obrazloženje:** ponovljeni HTTP zahtjevi ili dvostruki klik ne smiju stvoriti više narudžbi za jednu namjernu predaju.

### 11. Meni i dostupnost pića (2026-11-27)
Voditelj može dodavati i uređivati stavke menija te privremeno označiti piće nedostupnim. Backend pri slanju narudžbe ponovno provjerava valjanost i dostupnost svih stavki. Cijena se pohranjuje kao snimka na narudžbi radi povijesne točnosti. Ova funkcionalnost ulazi u MVP u minimalnom opsegu; plaćanje i upravljanje zalihama nisu uključeni.

**Obrazloženje:** provjera pri zaprimanju sprječava naručivanje nedostupnih stavki, a snimka čuva podatak o cijeni u trenutku narudžbe.

### 12. Prijava i ovlasti zaposlenika (2026-11-27)
Konobari i voditelji moraju biti prijavljeni, a backend provodi ovlasti prema ulozi. Gost nema zaposlenički račun i pristupa isključivo tokenom stola. Koristi se standardni mehanizam autentikacije ASP.NET Corea; projekt ne implementira vlastito rukovanje lozinkama ili tokenima. Prijava i ovlasti zaposlenika ulaze u MVP u minimalnom opsegu.

**Obrazloženje:** zaposleničke radnje i podaci moraju biti zaštićeni na backendu, dok gostu nije potreban račun.

### 13. Povijest promjena (2026-11-27)
Sustav čuva narudžbe i sesije te bilježi ključne događaje: slanje, preuzimanje, isporuku, označavanje i razrješenje intervencije, zatvaranje sesije, potvrdu rasporeda i preraspodjelu. Evidencija sadrži vrijeme i zaposlenika koji je izvršio radnju. Za MVP se koristi relacijska evidencija; ne uvodi se event sourcing.

**Obrazloženje:** zapis ključnih radnji omogućuje praćenje odgovornosti i rekonstrukciju važnih promjena bez dodatne arhitekturne složenosti.

### 14. Istodobnost i real-time obavijesti (2026-11-27)
Baza i backend ostaju izvor istine. Prijelazi stanja provjeravaju se i promjene spremaju prije slanja SignalR obavijesti. Baza/atomarne izmjene osiguravaju da istodobne promjene, poput preuzimanja narudžbe, ne stvore neispravno stanje. Nakon ponovnog spajanja klijent dohvaća trenutačno stanje putem API-ja; SignalR nije trajna pohrana.

**Obrazloženje:** trajno stanje mora ostati ispravno i dohvatljivo čak i kada su zahtjevi istodobni ili klijent propusti obavijest.

## Open questions

### NEPOTVRĐENO — Trajanje tokena izdanog skeniranjem QR koda
Odlukom je utvrđeno da je token kratkotrajan, ali nije određeno njegovo točno trajanje.

**Preporuka:** postaviti početno trajanje na 15 minuta i držati ga u konfiguraciji. Gost kojem token istekne može ponovno skenirati QR kod. Neovisno o isteku, zahtjev i dalje mora provjeriti aktivno stanje sesije u bazi, a token izdan prije zatvaranja prethodne sesije mora ostati nevažeći.

Record new decisions here with a date and a short explanation.
Do not silently change confirmed decisions.
