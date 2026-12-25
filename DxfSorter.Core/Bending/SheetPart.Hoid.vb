Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports DxfSorter.Drafting

Namespace Bending

    ' 1.40.0: lehtdetaili hoidmine STEP-failis ja peegelpilt. Salvestatud STEP on tavaline tahkis, mida loevad kõik programmid; seinte
    ' kõrgused, nihked, avad ja nurgad on lisaks faili alguses kommentaarina (ISO 10303-21 lubab kommentaare, teised programmid jätavad
    ' need vahele). Kui faili kuju on vahepeal muudetud, siis kontrollsumma ei klapi ja detail loetakse kujust nagu võõras fail.
    Partial Public NotInheritable Class SheetPart

        ''' <summary>Materjali nimi pingi andmetes; tühi, kui ei ole valitud.</summary>
        Public Property Material As String = ""

        Private Const NoteStart As String = "/* Lehemeister leht 1 "

        Private Shared Function N(value As Double) As String
            Return value.ToString("R", CultureInfo.InvariantCulture)
        End Function

        Private Shared Function Words(curve As DraftCurve) As String
            If curve.IsArc Then Return "A " & String.Join(" ", {curve.Center.X, curve.Center.Y, curve.Radius, curve.StartAngle, curve.Sweep}.Select(AddressOf N))
            Return "L " & String.Join(" ", {curve.A.X, curve.A.Y, curve.B.X, curve.B.Y}.Select(AddressOf N))
        End Function

        Private Shared Function Words(spot As Anchor) As String
            Return N(spot.U) & " " & If(spot.Right, "1", "0") & " " & N(spot.V) & " " & If(spot.Far, "1", "0")
        End Function

        Private Shared Function Flag(value As Boolean) As String
            Return If(value, "1", "0")
        End Function

        ''' <summary>Detaili kirjeldus tekstina: üks rida osa kohta, tühikutega eraldatud arvud.</summary>
        Public Function Describe() As String
            Dim text As New StringBuilder
            Dim row = Sub(parts As IEnumerable(Of String)) text.Append(String.Join(" ", parts)).Append(vbLf)
            row({"P", N(Thickness), N(KFactor), N(Root.X), N(Root.Y), CInt(Joint).ToString(CultureInfo.InvariantCulture), N(JointGap), Material.Replace(vbLf, " ").Replace(vbCr, " ")})
            For Each curve In Outline
                row({"O", Words(curve)})
            Next
            For Each wall In Flanges
                row({"F", wall.Id.ToString(CultureInfo.InvariantCulture), wall.Parent.ToString(CultureInfo.InvariantCulture), Words(wall.A), Words(wall.B), N(wall.Height), N(wall.Angle), N(wall.Radius), Flag(wall.Up),
                    N(wall.FromStart), N(wall.FromEnd), Flag(wall.Inside)})
            Next
            For Each cut In Cutouts
                row({"C", cut.Owner.ToString(CultureInfo.InvariantCulture)}.Concat(cut.Curves.Select(Function(curve) Words(curve))))
            Next
            For Each mark In Marks
                row({"M", N(mark.X1), N(mark.Y1), N(mark.X2), N(mark.Y2), N(mark.Angle), Flag(mark.Up), N(mark.Radius), N(mark.Length), N(mark.Zone)})
            Next
            For Each one In Corners
                row({"R", one.Owner.ToString(CultureInfo.InvariantCulture), Words(one.Spot), N(one.Size), Flag(one.Chamfer)})
            Next
            Return text.ToString()
        End Function

        ''' <summary>Kirjeldusest tagasi; vigase teksti korral FormatException.</summary>
        Public Shared Function FromText(text As String) As SheetPart
            Dim result As New SheetPart
            For Each line In text.Split({ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                Dim items = line.Split(" "c)
                Dim at = 1
                Dim word = Function() As String
                               at += 1
                               If at > items.Length Then Throw New FormatException("Lehe kirjeldus on poolik.")
                               Return items(at - 1)
                           End Function
                Dim number = Function() Double.Parse(word(), NumberStyles.Float, CultureInfo.InvariantCulture)
                Dim whole = Function() Integer.Parse(word(), NumberStyles.Integer, CultureInfo.InvariantCulture)
                Dim yes = Function() word() = "1"
                Dim curve = Function() As DraftCurve
                                If word() = "A" Then
                                    Dim cx = number(), cy = number(), r = number(), from = number(), sweep = number()
                                    Return DraftCurve.Arc(New DPoint(cx, cy), r, from, sweep)
                                End If
                                Dim x1 = number(), y1 = number(), x2 = number(), y2 = number()
                                Return DraftCurve.Line(New DPoint(x1, y1), New DPoint(x2, y2))
                            End Function
                Dim spot = Function() As Anchor
                               Dim one As Anchor
                               one.U = number() : one.Right = yes() : one.V = number() : one.Far = yes()
                               Return one
                           End Function
                Select Case items(0)
                    Case "P"
                        result.Thickness = number() : result.KFactor = number()
                        Dim x = number(), y = number()
                        result.Root = New DPoint(x, y)
                        result.Joint = CType(whole(), CornerJoint) : result.JointGap = number()
                        result.Material = String.Join(" ", items.Skip(at))
                    Case "O"
                        result.Outline.Add(curve())
                    Case "F"
                        Dim wall As New Flange With {.Id = whole(), .Parent = whole()}
                        wall.A = spot() : wall.B = spot() : wall.Height = number() : wall.Angle = number() : wall.Radius = number() : wall.Up = yes()
                        wall.FromStart = number() : wall.FromEnd = number() : wall.Inside = yes()
                        result.Flanges.Add(wall)
                    Case "C"
                        Dim cut As New Cutout With {.Owner = whole()}
                        While at < items.Length
                            cut.Curves.Add(curve())
                        End While
                        result.Cutouts.Add(cut)
                    Case "M"
                        result.Marks.Add(New DrawingBendMark With {.X1 = number(), .Y1 = number(), .X2 = number(), .Y2 = number(), .Angle = number(), .Up = yes(), .Radius = number(), .Length = number(), .Zone = number()})
                    Case "R"
                        Dim one As New Corner With {.Owner = whole()}
                        one.Spot = spot() : one.Size = number() : one.Chamfer = yes()
                        result.Corners.Add(one)
                End Select
            Next
            If result.Outline.Count = 0 OrElse Not (result.Thickness > 0) Then Throw New FormatException("Lehe kirjeldus on poolik.")
            Return result
        End Function

        ' Faili kuju kontrollsumma: DATA-osa ilma reavahetuste erinevuseta.
        Private Shared Function ShapeSum(content As String) As String
            Dim at = content.IndexOf("DATA;", StringComparison.Ordinal)
            If at < 0 Then Return ""
            Return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.Substring(at).Replace(vbCr, "")))).Substring(0, 32)
        End Function

        ''' <summary>Lisab STEP-faili algusesse detaili kirjelduse.</summary>
        Private Sub Remember(fileName As String)
            Dim content = File.ReadAllText(fileName)
            Dim at = content.IndexOf("HEADER;", StringComparison.Ordinal)
            If at < 0 Then Return
            at = content.IndexOf(ControlChars.Lf, at) + 1
            Dim packed = Convert.ToBase64String(Encoding.UTF8.GetBytes(Describe()))
            Dim note As New StringBuilder(NoteStart & ShapeSum(content) & vbLf)
            For k = 0 To packed.Length - 1 Step 100
                note.Append(packed, k, Math.Min(100, packed.Length - k)).Append(vbLf)
            Next
            note.Append("*/").Append(vbLf)
            File.WriteAllText(fileName, content.Insert(at, note.ToString()), New UTF8Encoding(False))
        End Sub

        ''' <summary>Meie enda salvestatud detail koos seinte ja avade kirjeldusega; Nothing: võõras või vahepeal muudetud fail.</summary>
        Public Shared Function Recall(fileName As String) As SheetPart
            Dim content = File.ReadAllText(fileName)
            Dim at = content.IndexOf(NoteStart, StringComparison.Ordinal)
            If at < 0 OrElse at > 4000 Then Return Nothing
            Dim last = content.IndexOf("*/", at, StringComparison.Ordinal)
            If last < 0 Then Return Nothing
            Dim rows = content.Substring(at + NoteStart.Length, last - at - NoteStart.Length).Split({ControlChars.Lf, ControlChars.Cr}, StringSplitOptions.RemoveEmptyEntries)
            If rows.Length < 2 OrElse rows(0).Trim() <> ShapeSum(content) Then Return Nothing
            Try
                Dim result = FromText(Encoding.UTF8.GetString(Convert.FromBase64String(String.Concat(rows.Skip(1)))))
                result.Fold("")
                Return result
            Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is OverflowException
                Return Nothing
            End Try
        End Function

        ' ---------- peegelpilt ----------

        ''' <summary>Sama detail peegelpildis (vasak ja parem): painded jäävad samale poole üles või alla.</summary>
        Public Function Mirrored() As SheetPart
            Dim known = Frames()
            Dim points = Outline.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
            ' Põhiplaat jääb samasse kohta: telg on selle keskel.
            Dim axis = points.Min(Function(p) p.X) + points.Max(Function(p) p.X)
            Dim over = DraftMove.Mirror(New DPoint(axis / 2, 0), New DPoint(0, 1))
            Dim result As New SheetPart With {.Thickness = Thickness, .KFactor = KFactor, .Joint = Joint, .JointGap = JointGap, .Material = Material, .Root = over.Place(Root)}
            result.Outline.AddRange(Enumerable.Reverse(Outline).Select(Function(curve) curve.Moved(over).Reversed()))
            Dim flat = Function(spot As Anchor) As Anchor
                           Dim p = over.Place(New DPoint(spot.U, spot.V))
                           Return New Anchor With {.U = p.X, .V = p.Y}
                       End Function
            Dim turned = Function(spot As Anchor) New Anchor With {.U = spot.U, .Right = Not spot.Right, .V = spot.V, .Far = spot.Far}
            For Each wall In Flanges
                Dim copy_ = wall.Copy()
                copy_.A = If(wall.Parent = 0, flat(wall.B), turned(wall.B))
                copy_.B = If(wall.Parent = 0, flat(wall.A), turned(wall.A))
                copy_.FromStart = wall.FromEnd
                copy_.FromEnd = wall.FromStart
                result.Flanges.Add(copy_)
            Next
            For Each cut In Cutouts
                Dim move = If(cut.Owner = 0, over, Nothing)
                If cut.Owner <> 0 Then
                    Dim wide = known(cut.Owner).Length
                    move = DraftMove.Mirror(New DPoint(wide / 2, 0), New DPoint(0, 1))
                End If
                result.Cutouts.Add(New Cutout With {.Owner = cut.Owner, .Curves = Enumerable.Reverse(cut.Curves).Select(Function(curve) If(curve.IsCircle, curve.Moved(move), curve.Moved(move).Reversed())).ToList()})
            Next
            For Each one In Corners
                Dim copy_ = one.Copy()
                copy_.Spot = If(one.Owner = 0, flat(one.Spot), turned(one.Spot))
                result.Corners.Add(copy_)
            Next
            For Each mark In Marks
                Dim a = over.Place(New DPoint(mark.X1, mark.Y1)), b = over.Place(New DPoint(mark.X2, mark.Y2))
                result.Marks.Add(New DrawingBendMark With {.X1 = b.X, .Y1 = b.Y, .X2 = a.X, .Y2 = a.Y, .Angle = mark.Angle, .Up = mark.Up, .Radius = mark.Radius, .Length = mark.Length, .Zone = mark.Zone})
            Next
            Return result
        End Function
    End Class
End Namespace
