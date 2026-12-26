Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Namespace StepImport

    ''' <summary>
    ''' CADability kirjutab STEP-faili iga keha kaks korda: eraldi tootena ja veel kord ühise koostu osana (MAPPED_ITEM samal kohal). Teised
    ''' CAD-id avavad siis kaks keha teineteise sees (1.43.0, leitud toru ja lehe ühisel salvestamisel). Kui koostus on ainult kordused, võetakse
    ''' koost failist välja. Kui koostus on ka jooni, jääb koost tervikuna ja välja võetakse kehade ja joonte eraldi tooted: CADability loeb sellisest failist
    ''' ainult koostu, ilma kehadeta koost avaneks tagasi ainult joontena. Nihutatud osad jäävad alles.
    ''' </summary>
    Public NotInheritable Class StepTidy
        Private Sub New()
        End Sub

        ''' <summary>True, kui kordus eemaldati.</summary>
        Public Shared Function DropRepeatedBodies(fileName As String) As Boolean
            Dim text = File.ReadAllText(fileName, Encoding.UTF8)
            Dim rows = Regex.Matches(text, "^#(\d+)\s*=\s*([A-Z0-9_]+)\s*\((.*)\)\s*;[ \t]*\r?$", RegexOptions.Multiline)
            Dim kinds As New Dictionary(Of Integer, (Kind As String, Refs As List(Of Integer), Text As String))
            For Each row As Match In rows
                Dim body = row.Groups(3).Value
                kinds(Integer.Parse(row.Groups(1).Value)) = (row.Groups(2).Value, Regex.Matches(body, "#(\d+)").Select(Function(one) Integer.Parse(one.Groups(1).Value)).ToList(), body)
            Next
            Dim kindOf = Function(id As Integer) If(kinds.ContainsKey(id), kinds(id).Kind, "")
            Dim numbers = Function(id As Integer) Regex.Matches(kinds(id).Text, "-?\d+\.?\d*(?:[eE][-+]?\d+)?").Select(Function(one) Double.Parse(one.Value, Globalization.CultureInfo.InvariantCulture)).ToArray()
            Dim same = Function(id As Integer, x As Double, y As Double, z As Double) As Boolean
                           If Not kinds.ContainsKey(id) Then Return False
                           Dim n = numbers(id)
                           Return n.Length = 3 AndAlso Math.Abs(n(0) - x) + Math.Abs(n(1) - y) + Math.Abs(n(2) - z) < 0.000000001
                       End Function
            Dim atHome = Function(id As Integer) kindOf(id) = "AXIS2_PLACEMENT_3D" AndAlso kinds(id).Refs.Count = 3 AndAlso same(kinds(id).Refs(0), 0, 0, 0) AndAlso same(kinds(id).Refs(1), 0, 0, 1) AndAlso same(kinds(id).Refs(2), 1, 0, 0)
            Dim owned = kinds.Where(Function(one) one.Value.Kind = "SHAPE_DEFINITION_REPRESENTATION" AndAlso one.Value.Refs.Count = 2).ToList()
            Dim drop As New HashSet(Of Integer)
            ' Toode: PRODUCT_DEFINITION_SHAPE → PRODUCT_DEFINITION → … → PRODUCT.
            Dim productOf = Function(start As Integer) As List(Of Integer)
                                Dim found As New List(Of Integer), at = start
                                While kindOf(at).StartsWith("PRODUCT", StringComparison.Ordinal) AndAlso Not kindOf(at).EndsWith("CONTEXT", StringComparison.Ordinal)
                                    found.Add(at)
                                    If kindOf(at) = "PRODUCT" OrElse kinds(at).Refs.Count = 0 Then Exit While
                                    at = kinds(at).Refs(0)
                                End While
                                Return found
                            End Function
            ' Miski muu ei tohi eemaldatavale viidata.
            Dim free = Function(chain As List(Of Integer)) Not kinds.Any(Function(one) Not chain.Contains(one.Key) AndAlso one.Value.Refs.Any(Function(id) chain.Contains(id)))
            For Each link In owned
                Dim shape = link.Value.Refs(1)
                If kindOf(shape) <> "SHAPE_REPRESENTATION" Then Continue For
                Dim items = kinds(shape).Refs.Take(kinds(shape).Refs.Count - 1).ToList()
                Dim placed = Function(id As Integer, accepts As Predicate(Of Integer)) As Boolean
                                              If kindOf(id) <> "MAPPED_ITEM" Then Return False
                                              Dim refs = kinds(id).Refs
                                              If refs.Count <> 2 OrElse kindOf(refs(0)) <> "REPRESENTATION_MAP" OrElse Not atHome(refs(1)) Then Return False
                                              Dim source = kinds(refs(0)).Refs
                                              Return source.Count = 2 AndAlso atHome(source(0)) AndAlso accepts(source(1)) AndAlso owned.Any(Function(other) other.Value.Refs(1) = source(1))
                                          End Function
                Dim repeats = items.Where(Function(id) placed(id, Function(shown) kindOf(shown) = "ADVANCED_BREP_SHAPE_REPRESENTATION")).ToList()
                If repeats.Count = 0 Then Continue For
                If items.All(Function(id) repeats.Contains(id) OrElse kindOf(id) = "AXIS2_PLACEMENT_3D") Then
                    Dim chain As New List(Of Integer)(repeats)
                    chain.AddRange(repeats.Select(Function(id) kinds(id).Refs(0)))
                    chain.AddRange({link.Key, shape})
                    chain.AddRange(productOf(link.Value.Refs(0)))
                    If free(chain) Then drop.UnionWith(chain)
                Else
                    ' Ka joontel on oma toode koostu kõrval: teine CAD näeks iga joont kaks korda.
                    Dim wires = items.Where(Function(id) placed(id, Function(shown) kindOf(shown) = "SHAPE_REPRESENTATION" AndAlso kinds(shown).Refs.Count > 1 AndAlso
                                                                    kinds(shown).Refs.Take(kinds(shown).Refs.Count - 1).All(Function(one) kindOf(one) = "GEOMETRIC_CURVE_SET" OrElse kindOf(one) = "GEOMETRIC_SET")))
                    For Each id In repeats.Concat(wires).ToList()
                        Dim body = kinds(kinds(id).Refs(0)).Refs(1)
                        For Each own In owned.Where(Function(other) other.Value.Refs(1) = body)
                            Dim chain As New List(Of Integer) From {own.Key}
                            chain.AddRange(productOf(own.Value.Refs(0)))
                            drop.UnionWith(If(free(chain), chain, {own.Key}.ToList()))
                        Next
                    Next
                End If
            Next
            If drop.Count = 0 Then Return False
            Dim made As New StringBuilder(text.Length), last = 0
            For Each row As Match In rows
                If Not drop.Contains(Integer.Parse(row.Groups(1).Value)) Then Continue For
                made.Append(text, last, row.Index - last)
                last = row.Index + row.Length
                If last < text.Length AndAlso text(last) = vbLf Then last += 1
            Next
            made.Append(text, last, text.Length - last)
            File.WriteAllText(fileName, made.ToString(), New UTF8Encoding(False))
            Return True
        End Function
    End Class
End Namespace
