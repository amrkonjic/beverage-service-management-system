
# Beverage Service Management System (BSMS)

## 1. Svrha projekta

BSMS je web aplikacija za upravljanje narudžbama pića u hotelskom buffet restoranu.

Gost skenira QR kod na stolu, otvara digitalni meni i šalje narudžbu. Konobar na svom uređaju vidi pristigle narudžbe, preuzima ih u obradu i označava kada su isporučene. Voditelj restorana nadzire rad, vidi narudžbe i rješava situacije koje zahtijevaju dodatnu intervenciju.

Aplikacija se razvija kao osobni edukacijski projekt. Poseban naglasak je na backendu, poslovnim pravilima, real-time komunikaciji, konkurentnosti i pouzdanosti sustava.

## 2. Opseg prve verzije (MVP)

Prva verzija obuhvaća samo dio restorana koji radi po buffet/self-service principu naručivanja pića putem QR koda.

Tradicionalni dio restorana u kojem gosti naručuju izravno od konobara nije dio aplikacije.

### Uloge

- Guest: pregledava meni i šalje narudžbe putem QR koda.
- Waiter: vidi pristigle narudžbe, preuzima ih u obradu, označava isporuku i upravlja svojim stolovima.
- Manager: nadzire narudžbe i stolove te obrađuje situacije koje zahtijevaju intervenciju.

## 3. QR kod i pristup gosta

- Svaki stol ima svoj QR kod.
- QR kod identificira stol, a ne konkretnu grupu gostiju.
- Skeniranje QR koda izdaje potpisani pre-order token bez stvaranja sesije. Pre-order token vrijedi 15 minuta; token vezan uz sesiju vrijedi 12 sati. Oba su trajanja konfigurabilna.
- Prva uspješno zaprimljena narudžba otvara sesiju stola.
- Dok je sesija aktivna, sve nove narudžbe za taj stol pripadaju toj sesiji. Sustav ne razlikuje grupe gostiju koje istodobno koriste isti stol.
- Nakon zatvaranja sesije token vezan uz nju ne omogućuje nove narudžbe. Pre-order token bez `sessionId` odbija se ako je njegov `iat` manji ili jednak vremenu zadnjeg zatvaranja sesije za stol, uz usporedbu na razini sekunde. Gost tada treba ponovno skenirati QR kod.
- Istek tokena ne zamjenjuje provjeru sesije u bazi; token vezan uz sesiju prihvaća se samo ako sesija postoji, aktivna je i pripada stolu iz tokena.

## 4. Životni ciklus narudžbe

Nova narudžba pojavljuje se u odjeljku pristiglih narudžbi.

Konobar je može povući (drag and drop) u odjeljak "U tijeku" ili "Preuzete narudžbe".

Preuzimanje narudžbe znači da je konobar preuzeo odgovornost za njezinu isporuku. To nije priprema pića niti potvrda da je šank zaprimio narudžbu.

Kada konobar isporuči narudžbu:

- Klik na točnicu označava da je narudžba isporučena i da nije prijavljen problem.
- Klik na X označava da je narudžba isporučena, ali zahtijeva intervenciju voditelja prije naplate.

Obje radnje uklanjaju narudžbu iz odjeljka "U tijeku".

Važno:
- X NIJE odbijanje narudžbe.
- X NIJE otkazivanje narudžbe.
- Točnica i X obje znače da je narudžba isporučena.
- Razlika je u tome zahtijeva li narudžba dodatnu obradu voditelja.

Isporuka narudžbe ne znači da je narudžba ili sesija stola konačno zaključena.

Model podataka treba odvojiti stanje isporuke od informacije o potrebi intervencije voditelja. Ne svoditi obje informacije na jedno značenje statusa bez analize.

## 5. Životni ciklus stola i sesije

Stol je slobodan dok nema aktivnu sesiju.

Kada backend zaprimi prvu valjanu narudžbu za slobodan stol:
- stvara se nova sesija stola;
- stol postaje zauzet.

Dok je sesija aktivna, sve nove narudžbe za taj stol povezuju se s tom sesijom, neovisno o tome koristi li stol ista ili druga grupa gostiju.

Nakon isporuke pića stol ostaje zauzet, bez obzira na to je li konobar kliknuo točnicu ili X.

U prvoj verziji konobar ručno potvrđuje da je stol naplaćen i zatvara sesiju. Time stol ponovno postaje slobodan.

Sustav u prvoj verziji ne obrađuje plaćanje niti izrađuje račun. Ručno zatvaranje sesije samo bilježi da je osoblje potvrdilo naplatu.

Zatvaranje sesije treba spriječiti daljnje narudžbe putem tokena te sesije i pre-order tokena izdanog prije ili u istoj sekundi zatvaranja.

Potrebno je razmotriti kako spriječiti zatvaranje sesije dok postoje narudžbe koje još zahtijevaju intervenciju voditelja.

## 6. Proces rada konobara

Konobar:
1. Vidi nove pristigle narudžbe.
2. Povlači narudžbu u "U tijeku".
3. Odlazi do kase i evidentira potrebna pića.
4. Preuzima pića od osoblja šanka.
5. Isporučuje pića gostima.
6. Označava isporuku točnicom ili X oznakom.
7. Nakon naplate ručno zatvara sesiju stola.

Sustav ne prati rad šanka, pripremu pića ni komunikaciju s kasom.

## 7. Odgovornosti sustava

Sustav treba:
- zaprimati i pohranjivati narudžbe;
- upravljati sesijama stolova;
- pratiti preuzimanje i isporuku narudžbi;
- evidentirati narudžbe koje zahtijevaju intervenciju;
- upravljati dodjelom stolova konobarima;
- prikazivati aktualno stanje u stvarnom vremenu;
- spriječiti neispravne ili istovremene promjene stanja;
- ograničiti pristup podacima prema ulozi korisnika.

Baza podataka je izvor istine. Real-time komunikacija služi obavještavanju povezanih klijenata o promjenama.

## 8. Izvan opsega prve verzije

- Izrada i naplata računa.
- Podjela računa.
- Otkazivanje narudžbi.
- Integracija s kasom.
- Integracija sa šankom i praćenje pripreme pića.
- Upravljanje zalihama.
- Automatsko zatvaranje sesije nakon naplate.
- Tradicionalni dio restorana.

## 9. Tehnološki smjer

Planirani stack:
- C# i ASP.NET Core Web API
- .NET 10 LTS
- Entity Framework Core
- PostgreSQL
- SignalR
- React i TypeScript
- xUnit za testiranje

Projekt započinje kao modularni monolit, a ne kao skup mikroservisa.

## 10. Važni principi

- Poslovna pravila moraju biti validirana na backendu.
- Svaki zahtjev za novu narudžbu mora sadržavati UUID `Idempotency-Key`. Ponovljeni ključ za isti stol vraća izvornu narudžbu; tijelo ponovljenog zahtjeva ne uspoređuje se s izvornim, pa se i uz drukčije tijelo vraća prvi rezultat. Ključ koji pripada drugom stolu odbija se.
- Frontend ne smije biti izvor istine za stanje narudžbe ili stola.
- Promjene stanja moraju biti trajno spremljene prije slanja real-time obavijesti.
- Istovremeni zahtjevi ne smiju stvoriti nekonzistentno stanje.
- Važne promjene treba moći pratiti kroz povijest.
- Pristup gosta mora biti ograničen na odgovarajuću sesiju stola.
- Rješenja trebaju biti dovoljno jednostavna za razumijevanje i testiranje.
