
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

### 15. Trajanje gostujućih tokena (2026-12-04)
Token izdan skeniranjem QR koda prije prve narudžbe vrijedi 15 minuta, a token vezan uz sesiju vrijedi 12 sati. Oba trajanja konfigurabilna su u postavkama aplikacije. Istek tokena ne zamjenjuje provjeru stanja sesije u bazi; sesijski token prihvaća se samo dok pripadajuća sesija postoji, aktivna je i pripada stolu iz tokena.

Pre-order token bez `sessionId` odbacuje se ako je njegov `iat` manji ili jednak vremenu zadnjeg zatvaranja sesije za taj stol. Usporedba se radi na preciznosti sekunde, zaokruživanjem vremena zatvaranja naniže; token izdan u istoj sekundi zatvaranja odbacuje se. Gost tada treba ponovno skenirati QR kod.

**Obrazloženje:** kratko trajanje ograničava izloženost pre-order tokena, dok baza ostaje izvor istine za sesiju. Usporedba na razini sekunde odbacuje dvojben slučaj na sigurniju stranu.

### 16. Idempotentnost i validacija narudžbe gosta (2026-12-04)
Svaki zahtjev za novu narudžbu mora imati `Idempotency-Key` u UUID formatu. Ključ je jedinstven u bazi. Ako se ključ ponovi za isti stol, API vraća izvornu narudžbu bez stvaranja nove; ako je tijelo ponovljenog zahtjeva drukčije, tijela se ne uspoređuju i svejedno se vraća izvorna narudžba. Korištenje ključa koji pripada drugom stolu odbija se kao konflikt.

Stavke se validiraju na backendu: popis ne smije biti prazan, piće mora postojati i biti dostupno, isto piće ne smije se ponoviti u popisu, a količina mora biti od 1 do uključivo 20 po stavci. Naziv i cijena uzimaju se iz baze, a ne iz zahtjeva klijenta.

**Obrazloženje:** UUID i jedinstveni indeks ograničavaju dvostruko spremanje pri ponovljenim HTTP zahtjevima. Vraćanje prvog rezultata bez usporedbe tijela pojednostavljuje ponavljanje nakon mrežnog prekida; prihvaćeno je ograničenje da klijent može poslati izmijenjeno tijelo pod istim ključem, a da API to ne prijavi.

### 17. Istodobno otvaranje sesije i spremanje narudžbe (2026-12-04)
Prva valjana narudžba i nova sesija spremaju se jednim `SaveChanges` pozivom, unutar EF Core transakcije. Parcijalni unique indeks u PostgreSQL-u jamči najviše jednu aktivnu sesiju po stolu. Ako dva zahtjeva istodobno pokušaju otvoriti sesiju, zahtjev koji izgubi utrku prepoznaje povredu indeksa po SQLSTATE-u `23505` i imenu ograničenja, očisti EF Core `ChangeTracker`, učita aktivnu sesiju pobjednika i jednom ponovno pokuša spremiti narudžbu. Retry stvara novu instancu `Order`; vrijednosne stavke narudžbe mogu se ponovno koristiti.

Ako retry pogodi jedinstveni indeks idempotency ključa, API učitava i vraća već spremljenu narudžbu. Ako retry ne uspije iz drugog razloga, API vraća `409 Conflict` s uputom gostu da pokuša ponovno. Povredu idempotency indeksa iz prvog pokušaja također API obrađuje učitavanjem i vraćanjem postojeće narudžbe. Utrke se prepoznaju po SQLSTATE-u i imenu indeksa, ne po tekstu PostgreSQL poruke, te se bilježe na razini `Information`.

**Obrazloženje:** transakcija sprečava da neuspjela narudžba ostavi praznu sesiju. Unique indeksi su konačni autoritet pri utrci, a ograničeni retry pridružuje narudžbu sesiji pobjedničkog zahtjeva bez neograničenog ponavljanja.

### 18. Persistence odluke (2026-12-04)
PostgreSQL je relacijska baza i izvor istine. EF Core konfiguracije i migracije u Infrastructure projektu upravljaju shemom. `OrderItem` je vrijednosni objekt spremljen kao EF Core owned collection u zasebnoj tablici; cijene pića i stavki narudžbe spremaju se kao `numeric(10,2)`. Domenski enum-i spremaju se kao tekstualne vrijednosti, a ne kao numerički ordinali.

PostgreSQL `xmin` služi kao optimistic concurrency token za `Order`, `TableSession` i `Table`. Parcijalni unique indeks jamči najviše jednu aktivnu sesiju po stolu, a unique indeks na idempotency ključu jamči najviše jednu narudžbu po ključu.

**Obrazloženje:** relacijska pohrana i migracije daju trajnu, verzioniranu shemu. Owned collection čuva stavke kao dio životnog ciklusa narudžbe bez zasebnog domenskog identiteta. `xmin` otkriva konkurentne izmjene redaka, dok jedinstveni indeksi provode ključne invariants čak i kad zahtjevi stignu istodobno.

### 19. Identitet i životni ciklus računa zaposlenika (2026-12-04)
Za zaposlenike se koristi ASP.NET Core Identity Core, uz zasebnu autentikacijsku shemu i JWT za zaposlenike. Ključ za potpisivanje zaposleničkih tokena mora biti različit od ključa za gostujuće tokene. Prijava primjenjuje zaključavanje nakon pet neuspjelih pokušaja tijekom 15 minuta; trajanje tokena konfigurabilno je i zadano iznosi 12 sati.

Razvojni seed stvara razvojne račune voditelja i konobara samo kada je konfigurirana razvojna lozinka. Produkcijski postupak stvaranja i upravljanja računima još nije definiran i mora se odlučiti prije produkcijske uporabe.

Domenski zapisi koji referenciraju zaposlenika čuvaju njegov ID kao `Guid`, bez foreign keya prema tablicama Identity. Deaktivacija računa sprječava nove prijave, ali ne opoziva već izdani JWT; on se prihvaća do isteka. Trenutačno ne postoji mehanizam za trenutačno opozivanje tokena.

**Obrazloženje:** Identity preuzima pohranu vjerodajnica i zaštitu od ponavljanih neuspjelih prijava, a odvojeni ključ i shema razdvajaju povjerenje zaposlenika od gostujućeg pristupa. ID bez foreign keya čuva povijesnu atribuciju i kad se račun ukloni. Ograničenja izdavanja i opoziva tokena moraju biti jasna kako bi se prije produkcije mogao odabrati odgovarajući postupak upravljanja računima.

### 20. Audit tijekova konobara i istodobna preraspodjela (2026-12-04)
Ključne radnje C2 — slanje narudžbe, preuzimanje, isporuka te zahtjev za intervencijom — stvaraju audit zapise. Audit zapis dodaje se u isti `DbContext` i sprema se atomarno sa stanjem narudžbe/sesije; audit writer samostalno ne poziva `SaveChanges`. U C2 nije uvedena API ruta za čitanje audit povijesti; opseg, filtriranje i ovlasti takve rute moraju se zasebno definirati prije njezina dodavanja.

Preraspodjela stolova ne uvodi se dok se ne definira ponašanje pri istodobnoj preraspodjeli i preuzimanju narudžbe. Implementacija mora koristiti zaključavanje redaka kako provjera dodjele i promjena odgovornosti ne bi koristile zastarjelo stanje. Točan poslovni ishod utrke i HTTP odgovor za zahtjev koji izgubi utrku moraju biti definirani i testirani prije implementacije C4.

**Obrazloženje:** zajedničko spremanje sprječava audit zapis bez odgovarajuće promjene stanja. Odgođena odluka o preraspodjeli sprečava da se nejasnoća u odgovornosti pretvori u nedosljedno stanje ili neovlašteno preuzimanje.

### 21. Zatvaranje sesije i neisporučene narudžbe (2026-12-05)
Sesija se ne može zatvoriti dok ima neisporučenih narudžbi (`New` ili `InProgress`) ili neriješenih intervencija. U MVP-u nema otkazivanja narudžbe: ako gost ode, konobar isporučuje narudžbu s oznakom X, a voditelj razrješuje intervenciju obveznom napomenom prije zatvaranja sesije.

**Obrazloženje:** zatvaranje potvrđuje završetak rada i naplate za sesiju; zato nijedna narudžba ne smije ostati neisporučena niti čekati odluku voditelja. Oznaka X čuva postojeće značenje uspješne isporuke uz evidentiranje problema, bez uvođenja otkazivanja.

### 22. SignalR obavijesti zaposlenicima (2026-12-06)
SignalR hub `/hubs/staff` dostupan je samo autentificiranim zaposlenicima. Server šalje događaj `changed` s jednim argumentom `{ type }`: `orderSubmitted` za novu narudžbu gosta, a `changed` za ostale promjene. Poruka ne sadrži podatke o narudžbi, stolu ni sesiji; SignalR nije pohrana ni izvor istine.

Obavijest se šalje tek nakon uspješnog spremanja odnosno commita promjene. Nova narudžba obavještava voditelje i konobara zaduženog za stol, ako postoji. Preuzimanje, isporuka, razrješenje intervencije i zatvaranje sesije obavještavaju voditelje i konobara zaduženog za stol. Dodjela ili preraspodjela obavještava voditelje te konobare iz stare i nove dodjele zahvaćenih stolova. Zaključavanje rasporeda obavještava samo voditelje. Gosti se ne spajaju na hub.

Voditelji se ciljaju grupom `managers`, a konobari prema ID-u zaposlenika. Preglednik šalje zaposlenički JWT kroz query parametar `access_token` samo za putanju huba jer pri WebSocket spajanju ne može postaviti `Authorization` zaglavlje. Nakon spajanja ili ponovnog spajanja klijent ponovno dohvaća trenutačno stanje putem postojećih REST ruta.

Prihvaćena ograničenja: obavijesti se mogu izgubiti, pa klijent mora ponovno dohvatiti stanje; istek JWT-a ne prekida automatski već uspostavljenu vezu; implementacija podržava jednu instancu poslužitelja i nema backplane. Token u URL-u može se pojaviti u zapisnicima, stoga se query string ne zapisuje u logove.

**Obrazloženje:** kratka obavijest potiče osvježavanje već autoriziranog REST stanja bez dupliciranja podataka ili zaobilaženja pravila vidljivosti. Spremanje prije slanja čuva bazu kao izvor istine i omogućuje klijentu da odmah nakon primitka dohvati novo stanje.

## Open questions

- Prije C4 treba definirati točan ishod i HTTP odgovor za utrku između preuzimanja narudžbe i preraspodjele stola te ih provesti i testirati uz zaključavanje redaka.
- Prije produkcijske uporabe treba definirati siguran postupak stvaranja i upravljanja računima zaposlenika te odlučiti treba li trenutačno opozivanje već izdanih tokena.

Record new decisions here with a date and a short explanation.
Do not silently change confirmed decisions.
