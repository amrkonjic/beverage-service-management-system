# Beverage Service Management System (BSMS)

BSMS je web-aplikacija za upravljanje narudžbama pića u hotelskom buffet
restoranu. Gosti skeniraju QR kod stola, pregledavaju meni i šalju narudžbe.
Konobari obrađuju narudžbe, a voditelji nadziru situacije koje zahtijevaju
dodatnu intervenciju.

## Početni tehnološki stack

- C# i ASP.NET Core Web API na .NET 10
- xUnit za testiranje
- React i TypeScript (planirano)
- Entity Framework Core i PostgreSQL (planirano)
- SignalR (planirano)

## Struktura projekta

```text
src/
├── backend/
│   └── BeverageService.Api/
└── frontend/
tests/
└── BeverageService.Api.Tests/
docs/
BeverageService.slnx
```

`BeverageService.Api` je backend aplikacija. `BeverageService.Api.Tests`
sadrži testove i referencira backend projekt. Frontend i dokumentacija
trenutno su pripremljeni za sljedeće iteracije.

## Lokalni razvoj

Preduvjet je instaliran .NET SDK 10.

### Obnova ovisnosti

```powershell
dotnet restore BeverageService.slnx
```

### Build

```powershell
dotnet build BeverageService.slnx
```

### Pokretanje testova

```powershell
dotnet test BeverageService.slnx
```

### Pokretanje API-ja

```powershell
dotnet run --project src\backend\BeverageService.Api
```

U ovoj početnoj iteraciji nema poslovne logike, baze podataka, autentikacije,
SignalR-a ni React aplikacije.