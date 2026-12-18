# Day 1 – Piece 2: Hello TypeScript and C#

## Objective

The objective of this exercise was to create and execute simple programs in TypeScript and C#, understand their execution processes, and reflect on what I learned.

## 1. TypeScript

**File:** `hello.ts/hello.ts`

**Node.js version:** `v24.23.0`

### Execution

```powershell
cd Day1/piece2/hello.ts
node hello.ts
```

### Output

```text
Hello, PRANALI!!
```

Node.js v24 supports direct execution of TypeScript files containing erasable type syntax by stripping type annotations before execution. However, Node.js does not perform TypeScript type-checking. The TypeScript compiler (`tsc`) is required for static type-checking.

## 2. C#

**Project:** `hello-cs`

**.NET SDK version:** `10.0.404`

### Execution

```powershell
cd Day1/piece2/hello-cs
dotnet run
```

### Output

```text
HELLO PRANALI! Welcome to THINKBRIDGE
```

The `dotnet run` command builds and executes the console application. The `.csproj` file defines project settings such as the target framework and output type, which MSBuild uses during the build process.

## 3. Reflection – What Surprised Me?

What surprised me most was that Node.js v24.23.0 could execute my `.ts` file directly using `node hello.ts`, without requiring me to manually compile it into JavaScript first. I had assumed that TypeScript always needed a separate compilation step before execution. I learned that Node.js can strip supported TypeScript type annotations and execute the remaining JavaScript, but it does not perform type-checking. For actual type-checking, I still need the TypeScript compiler (`tsc`).
