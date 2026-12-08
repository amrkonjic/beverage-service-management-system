# Beverage Service Management System (BSMS)

BSMS je web-aplikacija za upravljanje narudžbama pića u hotelskom buffet
restoranu. Gosti skeniraju QR kod stola, pregledavaju digitalni meni i šalju
narudžbe. Konobari obrađuju narudžbe, a voditelji nadziru situacije koje
zahtijevaju dodatnu intervenciju.

## Tehnološki stack

- C# i ASP.NET Core Web API na .NET 10
- Entity Framework Core i PostgreSQL
- xUnit za jedinične i integracijske testove
- React, TypeScript, Tailwind CSS i SignalR klijent za frontend

## Struktura projekta

- `BeverageService.Api` — HTTP API, gostujući servis i razvojni seed.
- `BeverageService.Domain` — domenski entiteti i poslovna pravila, bez EF Core
  ovisnosti.
- `BeverageService.Infrastructure` — `BsmsDbContext`, PostgreSQL mapiranja i
  migracije.
- `BeverageService.Api.Tests` — jedinični testovi domene.
- `BeverageService.Infrastructure.IntegrationTests` — testovi uz PostgreSQL
  pokrenut kroz Testcontainers.

## Pokretanje u razvoju

Preduvjeti su .NET SDK 10 i Docker Desktop s aktivnim Docker engineom. U
PowerShellu iz korijena repozitorija:

```powershell
Copy-Item .env.example .env
notepad .env
docker compose up -d

$dbPassword = (Get-Content .env | Where-Object { $_ -match '^POSTGRES_PASSWORD=' } | Select-Object -First 1) -replace '^POSTGRES_PASSWORD=', ''
$connectionString = "Host=localhost;Port=5433;Database=bsms;Username=bsms;Password=" + $dbPassword
dotnet user-secrets set "ConnectionStrings:Bsms" $connectionString --project src\backend\BeverageService.Api

$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$keyBytes = New-Object byte[] 32
$rng.GetBytes($keyBytes)
$jwtKey = [Convert]::ToBase64String($keyBytes)
$rng.Dispose()
dotnet user-secrets set "Guest:SigningKey" $jwtKey --project src\backend\BeverageService.Api

dotnet run --project src\backend\BeverageService.Api
```

Zamijeni oglednu lozinku u `.env` prije pokretanja baze. `dotnet user-secrets`
čuva connection string i ključ lokalno izvan repozitorija; `appsettings.json`
ostaje za nesenzitivne postavke. U Development okruženju API pri pokretanju
primjenjuje migracije i ubacuje razvojne stolove i pića samo ako je baza prazna.
U logu će se ispisati `PublicCode` za svaki stol.

### Build i testovi

```powershell
dotnet restore BeverageService.slnx
dotnet build BeverageService.slnx
dotnet test BeverageService.slnx
```

Integracijski testovi pokreću vlastiti PostgreSQL kontejner, zato Docker mora
biti dostupan i za `dotnet test`.

Gostujući API:

- `POST /api/guest/access` — šalje `tableCode` i izdaje gostujući token.
- `GET /api/guest/menu` — vraća dostupna pića; zahtijeva token.
- `POST /api/guest/orders` — šalje narudžbu; zahtijeva token i
  `Idempotency-Key` HTTP zaglavlje s UUID vrijednošću. Tijelo je JSON popis
  stavki s `drinkId` i `quantity` (od 1 do 20); cijena se uvijek čita iz baze.
  Prva predaja vraća 201, a ponavljanje istog ključa vraća spremljenu narudžbu
  s 200.

Primjeri za access, menu i narudžbe nalaze se u
[`src/backend/BeverageService.Api/requests.http`](src/backend/BeverageService.Api/requests.http).
Zamijeni `@tableCode` s `PublicCode`-om iz razvojnih logova, pošalji access
zahtjev, zatim kopiraj `accessToken` u `@accessToken`. Za sljedeću narudžbu
kopiraj `sessionToken` iz prvog odgovora u `@sessionToken`; pri ponavljanju
zahtjeva zadrži isti `Idempotency-Key`.

## Pokretanje frontenda

Frontend koristi Node.js 24 LTS (najmanje `24.15.0`; točna verzija razvojnog
okruženja navedena je u `src/frontend/.nvmrc`). Backend treba biti pokrenut na
`http://localhost:5088`, adresi iz `launchSettings.json`. U novom PowerShell
prozoru iz korijena repozitorija pokreni:

```powershell
Set-Location src\frontend
npm ci
npm run dev
```

Po želji se ciljna adresa API-ja može promijeniti prije pokretanja Vitea:

```powershell
$env:BSMS_API_URL = "http://localhost:5088"
npm run dev
```

Provjere frontenda pokreću se iz `src/frontend` naredbama `npm run lint`,
`npm run build` i `npm run test`.

Prijavi se razvojnim računom `waiter1@bsms.local` ili `manager@bsms.local`.
Lozinka je vrijednost `Seed:DefaultPassword` postavljena kroz `dotnet user-secrets`;
razvojni računi nastaju samo ako je ta vrijednost konfigurirana.
U ovoj iteraciji prikazuje se samo kostur aplikacije i prijava.

Za isprobavanje na mobitelu i računalu u istoj mreži pokreni frontend s
`npm run dev -- --host 0.0.0.0`, zatim na mobitelu otvori
`http://<IP-adresa-računala>:5173`. Vite prosljeđuje `/api` i `/hubs` backendu,
pa mobitel ne mora izravno pristupati API portu.
