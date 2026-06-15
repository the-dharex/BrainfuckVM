# BrainfuckVM

Intérprete de Brainfuck que reemplaza los símbolos clásicos con palabras clave legibles.
Compila el código fuente directamente a bytecode optimizado con saltos resueltos y fusión de instrucciones.

## Compilar y ejecutar

```bash
dotnet build
.\BrainfuckVM.exe programa.bf
```

## Sintaxis

| Palabra clave | Equivalente | Acción |
|---|---|---|
| `sig` | `>` | Mueve el puntero a la derecha |
| `ant` | `<` | Mueve el puntero a la izquierda |
| `inc` | `+` | Incrementa la celda actual |
| `dec` | `-` | Decrementa la celda actual |
| `out` | `.` | Imprime la celda actual como carácter ASCII |
| `in`  | `,` | Lee un carácter y lo guarda en la celda actual |
| `loop`| `[` | Inicio de bucle (salta al `end` si la celda es 0) |
| `end` | `]` | Fin de bucle (regresa al `loop` si la celda no es 0) |

Cualquier otro texto se ignora y puede usarse como comentario.

## Ejemplo — Hola Mundo

```
inc inc inc inc inc inc inc inc
loop
  sig inc inc inc inc
  loop
    sig inc inc  sig inc inc inc  sig inc inc inc  sig inc
    ant ant ant ant dec
  end
  sig inc  sig inc  sig dec  sig sig inc
  loop ant end
  ant dec
end
sig sig out  sig dec dec dec out  inc inc inc inc inc inc inc out out
inc inc inc out  sig sig out  ant dec out  ant out  inc inc inc out
dec dec dec dec dec dec out  dec dec dec dec dec dec dec dec out
sig sig out  inc out  sig sig inc inc out
```
