// Intérprete eficiente de Brainfuck con palabras clave propias.
// Palabras clave: sig=> ant=< inc=+ dec=- out=. in=, loop=[ end=]
//
// Compilar: dotnet run -- archivo.bf

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;

namespace BrainfuckVM;

/// <summary>
/// Tokens del lenguaje.
/// </summary>
internal enum Token : byte
{
    Sig,   // >
    Ant,   // <
    Inc,   // +
    Dec,   // -
    Out,   // .
    In,    // ,
    Loop,  // [
    End,   // ]
}

/// <summary>
/// Recorre el código fuente identificando directamente las
/// palabras clave como tokens, ignorando cualquier otro carácter.
/// </summary>
internal static class Tokenizer
{
    private static readonly (string Keyword, Token Tok)[] Keywords =
    [
        ("sig",  Token.Sig),
        ("ant",  Token.Ant),
        ("inc",  Token.Inc),
        ("dec",  Token.Dec),
        ("out",  Token.Out),
        ("in",   Token.In),
        ("loop", Token.Loop),
        ("end",  Token.End),
    ];

    public static List<Token> Tokenize(ReadOnlySpan<char> source)
    {
        var tokens = new List<Token>(source.Length / 3 + 4);
        int i = 0;
        int len = source.Length;

        while (i < len)
        {
            char c = source[i];

            if (char.IsLetter(c))
            {
                ReadOnlySpan<char> remaining = source[i..];
                bool matched = false;

                foreach (var (keyword, tok) in Keywords)
                {
                    int klen = keyword.Length;
                    if (remaining.Length >= klen &&
                        remaining[..klen].SequenceEqual(keyword))
                    {
                        int next = i + klen;
                        bool boundaryOk = next == len || !char.IsLetterOrDigit(source[next]);
                        if (boundaryOk)
                        {
                            tokens.Add(tok);
                            i = next;
                            matched = true;
                            break;
                        }
                    }
                }

                if (!matched)
                    i++; // letra que no forma parte de ninguna palabra clave -> se ignora
            }
            else
            {
                i++; // cualquier otro carácter se ignora
            }
        }

        return tokens;
    }
}

/// <summary>
/// Compila los tokens directamente a bytecode.
/// </summary>
internal sealed class BrainfuckInterpreter
{
    private const int TapeSize = 30_000;

    private enum Op : byte
    {
        Add,           // suma Arg a la celda actual
        MovePtr,       // desplaza el puntero Arg posiciones
        Output,        // out
        Input,         // in
        JumpIfZero,    // loop -> si celda == 0, salta a Arg+1
        JumpIfNotZero, // end  -> si celda != 0, salta a Arg+1
        SetZero,       // loop dec end / loop inc end => celda = 0
    }

    private readonly struct Instruction(BrainfuckInterpreter.Op code, int arg)
    {
        public readonly Op Code = code;
        public readonly int Arg = arg;
    }

    private readonly Instruction[] _program;
    private readonly byte[] _tape;

    private BrainfuckInterpreter(Instruction[] program)
    {
        _program = program;
        _tape = new byte[TapeSize];
    }

    /// <summary>
    /// Compila directamente desde el código fuente.
    /// </summary>
    public static BrainfuckInterpreter Compile(string source)
    {
        List<Token> tokens = Tokenizer.Tokenize(source);
        int n = tokens.Count;

        var program = new List<Instruction>(n);
        var loopStack = new Stack<int>();

        int i = 0;
        while (i < n)
        {
            Token t = tokens[i];

            switch (t)
            {
                case Token.Inc:
                case Token.Dec:
                    {
                        int delta = 0;
                        while (i < n && (tokens[i] == Token.Inc || tokens[i] == Token.Dec))
                        {
                            delta += tokens[i] == Token.Inc ? 1 : -1;
                            i++;
                        }
                        delta &= 0xFF;
                        if (delta != 0)
                            program.Add(new Instruction(Op.Add, delta));
                        continue;
                    }

                case Token.Sig:
                case Token.Ant:
                    {
                        int delta = 0;
                        while (i < n && (tokens[i] == Token.Sig || tokens[i] == Token.Ant))
                        {
                            delta += tokens[i] == Token.Sig ? 1 : -1;
                            i++;
                        }
                        if (delta != 0)
                            program.Add(new Instruction(Op.MovePtr, delta));
                        continue;
                    }

                case Token.Out:
                    program.Add(new Instruction(Op.Output, 0));
                    i++;
                    continue;

                case Token.In:
                    program.Add(new Instruction(Op.Input, 0));
                    i++;
                    continue;

                case Token.Loop:
                    {
                        // Patrón "loop dec end" o "loop inc end" => poner la celda a 0.
                        if (i + 2 < n &&
                            (tokens[i + 1] == Token.Dec || tokens[i + 1] == Token.Inc) &&
                            tokens[i + 2] == Token.End)
                        {
                            program.Add(new Instruction(Op.SetZero, 0));
                            i += 3;
                            continue;
                        }

                        program.Add(new Instruction(Op.JumpIfZero, -1)); // placeholder
                        loopStack.Push(program.Count - 1);
                        i++;
                        continue;
                    }

                case Token.End:
                    {
                        if (loopStack.Count == 0)
                            throw new InvalidOperationException($"'end' sin 'loop' correspondiente (token #{i}).");

                        int openIndex = loopStack.Pop();
                        program.Add(new Instruction(Op.JumpIfNotZero, openIndex));

                        int closeIndex = program.Count - 1;
                        program[openIndex] = new Instruction(Op.JumpIfZero, closeIndex);
                        i++;
                        continue;
                    }

                default:
                    i++;
                    continue;
            }
        }

        if (loopStack.Count != 0)
            throw new InvalidOperationException("'loop' sin 'end' correspondiente.");

        return new BrainfuckInterpreter([.. program]);
    }

    /// <summary>
    /// Ejecuta el programa compilado usando los streams indicados para E/S.
    /// </summary>
    public void Run(Stream input, Stream output)
    {
        var program = _program;
        var tape = _tape;
        int ptr = 0;
        int pc = 0;
        int progLen = program.Length;
        const int BufferSize = 4096;

        var outBuffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        int outCount = 0;

        try
        {
            while (pc < progLen)
            {
                ref readonly Instruction ins = ref program[pc];

                switch (ins.Code)
                {
                    case Op.Add:
                        unchecked
                        {
                            tape[ptr] = (byte)(tape[ptr] + ins.Arg);
                        }
                        pc++;
                        break;

                    case Op.MovePtr:
                        {
                            int newPtr = ptr + ins.Arg;
                            newPtr %= TapeSize;
                            if (newPtr < 0) newPtr += TapeSize;
                            ptr = newPtr;
                            pc++;
                            break;
                        }

                    case Op.SetZero:
                        tape[ptr] = 0;
                        pc++;
                        break;

                    case Op.Output:
                        outBuffer[outCount++] = tape[ptr];
                        if (outCount == outBuffer.Length)
                        {
                            output.Write(outBuffer, 0, outCount);
                            outCount = 0;
                        }
                        pc++;
                        break;

                    case Op.Input:
                        {
                            if (outCount > 0)
                            {
                                output.Write(outBuffer, 0, outCount);
                                outCount = 0;
                                output.Flush();
                            }

                            int b = input.ReadByte();
                            tape[ptr] = b == -1 ? (byte)0 : (byte)b;
                            pc++;
                            break;
                        }

                    case Op.JumpIfZero:
                        pc = tape[ptr] == 0 ? ins.Arg + 1 : pc + 1;
                        break;

                    case Op.JumpIfNotZero:
                        pc = tape[ptr] != 0 ? ins.Arg + 1 : pc + 1;
                        break;
                }
            }

            if (outCount > 0)
                output.Write(outBuffer, 0, outCount);

            output.Flush();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(outBuffer);
        }
    }
}

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--")
            args = args[1..];

        string sourceCode;

        if (args.Length >= 1 && File.Exists(args[0]))
        {
            sourceCode = File.ReadAllText(args[0]);
        }
        else if (args.Length >= 1)
        {
            sourceCode = string.Join(' ', args);
        }
        else
        {
            Console.Error.WriteLine("Uso: BrainfuckInterpreter <archivo.bf | código fuente>");
            Console.Error.WriteLine("Palabras clave: sig, ant, inc, dec, out, in, loop, end");
            return 1;
        }

        try
        {
            var interpreter = BrainfuckInterpreter.Compile(sourceCode);

            using Stream stdin = Console.OpenStandardInput();
            using Stream stdout = Console.OpenStandardOutput();

            interpreter.Run(stdin, stdout);
            stdout.Flush();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            Console.Error.Flush();
            return 1;
        }
    }
}