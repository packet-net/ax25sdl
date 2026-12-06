using Packet.Sdl.Render;

// Render print pages of each SDL state and subroutine page from its
// transcription (*.sdl.yaml), for every machine.
//
// Began as a port of ax25spec tools/render/render_model.py and is now the
// reference. The transcription is the model the code generators use: per
// event, every path from the event to the next state, each step typed
// (processing, signal up/down, subroutine, internal signal, decision branch,
// loop). This draws that model as printed SDL pages, with its own layout;
// yEd coordinates play no part.
//
// Per state:
//   1. Each event's paths are folded into a decision tree (shared prefixes),
//      identical tails are shared (joins), and runs of processing steps are
//      grouped into one box.
//   2. Each event is laid out as a column: the bigger branch of a decision
//      goes straight down, the other to the right; every line is horizontal
//      or vertical. A join that cannot be routed cleanly, or a column taller
//      than a page, is cut: the cut-off part becomes a continuation with an
//      off-page connector pair.
//   3. Columns are packed onto A4 landscape pages at a fixed scale, so text
//      is never below MinFontPt on paper. Event pages carry the state symbol,
//      title, bus and "Page N" connectors; continuations go on their own
//      pages, as figc4.5d does in the 1998 spec.
//   4. Checks (any failure exits 1):
//      - every path through the laid-out symbols, following off-page
//        connectors, equals a path of the transcription and vice versa
//        (counted as multisets), and each save column is drawn as its
//        trigger followed by the Save symbol;
//      - every edge the layout must draw (each kid edge, a loop's body
//        entry, each loop-back edge) is drawn once, with its label, and no
//        loop is split across pieces;
//      - every continuation is on a page, and every connector's target has
//        a page number and a letter;
//      - no line crosses a symbol other than its own ends, no two symbols
//        of a piece overlap, no two pieces of a page overlap, and no piece
//        overlaps the header (title, state symbol, bus);
//      - text is at least MinFontPt on paper and the content fits the page.
//
// With --whole DIR, each figure is also drawn as one canvas for a web
// viewer (DIR/<fig>.svg and DIR/<fig>.json): the same layout with no page
// limits, ids prefixed with the figure id, event heads anchored, terminals
// and subroutine calls linked. It is checked as the pages are.
//
// With --doc MD on a full run, figure entries in MD are rewritten to point
// at the pages, and each region marked
//   <!-- BEGIN GENERATED state-tables <machine> -->
//   <!-- END GENERATED state-tables <machine> -->
// is filled with informative state tables for that machine: one table per
// figure, one row per transition arm, labels as transcribed (StateTables.cs).
//
// Usage:
//   dotnet run --project codegen/src/Packet.Sdl.Render -- -o DIR [--whole DIR] [machine/stem ...]

return Cli.Run(args, Console.Out, Console.Error);
