
---
name: Backend C# conventions
description: C# and ASP.NET Core implementation guidelines
applyTo: "src/backend/**/*.cs,tests/**/*.cs"
---

# Backend development guidelines

- Use modern, idiomatic C# compatible with the project's target framework.
- Follow nullable reference type conventions.
- Use dependency injection provided by ASP.NET Core.
- Keep controllers thin: they should handle HTTP concerns and delegate business logic.
- Use asynchronous methods for I/O operations.
- Do not expose database entities directly as API responses. Use appropriate request and response DTOs.
- Validate incoming requests and business rules on the backend.
- Keep methods and classes focused on one responsibility.
- Avoid unnecessary abstractions and premature generalization.
- Write tests for business rules and important edge cases.
- Explain unfamiliar C# syntax and framework features in Croatian.
- Explain why a particular implementation is preferable to simpler alternatives.
