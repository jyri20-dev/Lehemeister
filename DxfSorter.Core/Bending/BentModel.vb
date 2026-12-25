Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ''' <summary>Painutatud detaili kolmnurkvõrk (mm): lahtilaotuse kontuur voldituna mööda paindejooni, lehe paksusega.
    ''' Painde tsoon on ringkaar neutraalkiu raadiusega siseraadius + K·paksus; sirge osa pööratakse jäigalt.</summary>
    Public Class BentMesh
        Public ReadOnly Property Vertices As New List(Of Double())
        Public ReadOnly Property Triangles As New List(Of Integer())
        ''' <summary>1.41.0: iga kolmnurga lehe pool (1 = pealt, -1 = alt, 0 = lõigatud serv); tühi, kui võrgu tegija seda ei tea.</summary>
        Public ReadOnly Property Sides As New List(Of SByte)
        ''' <summary>Servi, mida kasutab ainult üks kolmnurk (0 = võrk on täiesti suletud).</summary>
        Public Property OpenEdges As Integer
        Public ReadOnly Property Notes As New List(Of String)

        Public Function Describe() As String
            If Vertices.Count = 0 Then Return "Mudel on tühi."
            Dim minX = Vertices.Min(Function(v) v(0)), maxX = Vertices.Max(Function(v) v(0))
            Dim minY = Vertices.Min(Function(v) v(1)), maxY = Vertices.Max(Function(v) v(1))
            Dim minZ = Vertices.Min(Function(v) v(2)), maxZ = Vertices.Max(Function(v) v(2))
            Return "Mudel " & (maxX - minX).ToString("0.#", CultureInfo.CurrentCulture) & " × " & (maxY - minY).ToString("0.#", CultureInfo.CurrentCulture) &
                " × " & (maxZ - minZ).ToString("0.#", CultureInfo.CurrentCulture) & " mm, " & Triangles.Count.ToString(CultureInfo.CurrentCulture) & " kolmnurka" &
                If(OpenEdges > 0, ", lahtisi servi " & OpenEdges.ToString(CultureInfo.CurrentCulture), "") & "."
        End Function

        Private Shared Function Inv(value As Double) As String
            Return value.ToString("0.#####", CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Binaar-STL.</summary>
        Public Sub WriteStl(fileName As String)
            Using stream As New FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None)
                Using writer As New BinaryWriter(stream)
                    Dim header(79) As Byte
                    Dim title = Encoding.ASCII.GetBytes("Lehemeister painutatud detail")
                    Array.Copy(title, header, Math.Min(title.Length, 80))
                    writer.Write(header)
                    writer.Write(CUInt(Triangles.Count))
                    For Each t In Triangles
                        Dim a = Vertices(t(0)), b = Vertices(t(1)), c = Vertices(t(2))
                        Dim ux = b(0) - a(0), uy = b(1) - a(1), uz = b(2) - a(2)
                        Dim vx = c(0) - a(0), vy = c(1) - a(1), vz = c(2) - a(2)
                        Dim nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx
                        Dim len = Math.Sqrt(nx * nx + ny * ny + nz * nz)
                        If len > 0 Then
                            nx /= len : ny /= len : nz /= len
                        End If
                        writer.Write(CSng(nx)) : writer.Write(CSng(ny)) : writer.Write(CSng(nz))
                        For Each p In {a, b, c}
                            writer.Write(CSng(p(0))) : writer.Write(CSng(p(1))) : writer.Write(CSng(p(2)))
                        Next
                        writer.Write(CUShort(0))
                    Next
                End Using
            End Using
        End Sub

        ''' <summary>3D DXF (3DFACE-olemid, R12 tekstivorming): avaneb igas CAD-is, DWG-na salvestab CAD.</summary>
        Public Sub WriteDxf(fileName As String)
            Using writer As New StreamWriter(fileName, False, New UTF8Encoding(False))
                writer.NewLine = vbLf
                writer.WriteLine("0") : writer.WriteLine("SECTION") : writer.WriteLine("2") : writer.WriteLine("ENTITIES")
                For Each t In Triangles
                    writer.WriteLine("0") : writer.WriteLine("3DFACE") : writer.WriteLine("8") : writer.WriteLine("0")
                    Dim corners = {Vertices(t(0)), Vertices(t(1)), Vertices(t(2)), Vertices(t(2))}
                    For i = 0 To 3
                        writer.WriteLine((10 + i).ToString(CultureInfo.InvariantCulture)) : writer.WriteLine(Inv(corners(i)(0)))
                        writer.WriteLine((20 + i).ToString(CultureInfo.InvariantCulture)) : writer.WriteLine(Inv(corners(i)(1)))
                        writer.WriteLine((30 + i).ToString(CultureInfo.InvariantCulture)) : writer.WriteLine(Inv(corners(i)(2)))
                    Next
                Next
                writer.WriteLine("0") : writer.WriteLine("ENDSEC") : writer.WriteLine("0") : writer.WriteLine("EOF")
            End Using
        End Sub

        ''' <summary>STEP AP203, tahkudega (FACETED_BREP). CAD-id loevad selle pinnamudelina, vajadusel õmble/sulge pinnad CAD-is.</summary>
        Public Sub WriteStep(fileName As String, partName As String)
            Dim name = If(String.IsNullOrWhiteSpace(partName), "Detail", partName.Replace("'", ""))
            Using writer As New StreamWriter(fileName, False, New UTF8Encoding(False))
                writer.NewLine = vbLf
                Dim n = 0
                Dim unused As Integer
                Dim add = Function(text As String) As Integer
                              n += 1
                              writer.WriteLine("#" & n.ToString(CultureInfo.InvariantCulture) & "=" & text & ";")
                              Return n
                          End Function
                Dim ref = Function(id As Integer) As String
                              Return "#" & id.ToString(CultureInfo.InvariantCulture)
                          End Function
                writer.WriteLine("ISO-10303-21;")
                writer.WriteLine("HEADER;")
                writer.WriteLine("FILE_DESCRIPTION(('Painutatud detail'),'2;1');")
                writer.WriteLine("FILE_NAME('" & Path.GetFileName(fileName).Replace("'", "") & "','2026-01-01T00:00:00',('Lehemeister'),(''),'Lehemeister','Lehemeister','');")
                writer.WriteLine("FILE_SCHEMA(('CONFIG_CONTROL_DESIGN'));")
                writer.WriteLine("ENDSEC;")
                writer.WriteLine("DATA;")
                Dim ac = add("APPLICATION_CONTEXT('configuration controlled 3d designs of mechanical parts and assemblies')")
                unused = add("APPLICATION_PROTOCOL_DEFINITION('international standard','config_control_design',1994," & ref(ac) & ")")
                Dim mc = add("MECHANICAL_CONTEXT('none'," & ref(ac) & ",'mechanical')")
                Dim pr = add("PRODUCT('" & name & "','" & name & "','',(" & ref(mc) & "))")
                unused = add("PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(" & ref(pr) & "))")
                Dim pf = add("PRODUCT_DEFINITION_FORMATION('',$," & ref(pr) & ")")
                Dim dc = add("DESIGN_CONTEXT(''," & ref(ac) & ",'design')")
                Dim pd = add("PRODUCT_DEFINITION('',$," & ref(pf) & "," & ref(dc) & ")")
                Dim ps = add("PRODUCT_DEFINITION_SHAPE('',$," & ref(pd) & ")")
                Dim lu = add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))")
                Dim au = add("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))")
                Dim su = add("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())")
                Dim um = add("UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.001)," & ref(lu) & ",'distance_accuracy_value','')")
                Dim ctx = add("(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((" & ref(um) & "))GLOBAL_UNIT_ASSIGNED_CONTEXT((" &
                              ref(lu) & "," & ref(au) & "," & ref(su) & "))REPRESENTATION_CONTEXT('',''))")
                Dim pointIds(Vertices.Count - 1) As Integer
                For i = 0 To Vertices.Count - 1
                    pointIds(i) = add("CARTESIAN_POINT('',(" & Inv(Vertices(i)(0)) & "," & Inv(Vertices(i)(1)) & "," & Inv(Vertices(i)(2)) & "))")
                Next
                Dim faceIds As New List(Of String)
                For Each t In Triangles
                    Dim loopId = add("POLY_LOOP('',(" & ref(pointIds(t(0))) & "," & ref(pointIds(t(1))) & "," & ref(pointIds(t(2))) & "))")
                    Dim boundId = add("FACE_BOUND(''," & ref(loopId) & ",.T.)")
                    faceIds.Add(ref(add("FACE('',(" & ref(boundId) & "))")))
                Next
                Dim shell = add("CLOSED_SHELL('',(" & String.Join(",", faceIds) & "))")
                Dim brep = add("FACETED_BREP('" & name & "'," & ref(shell) & ")")
                Dim origin = add("CARTESIAN_POINT('',(0.,0.,0.))")
                Dim dirZ = add("DIRECTION('',(0.,0.,1.))")
                Dim dirX = add("DIRECTION('',(1.,0.,0.))")
                Dim axis = add("AXIS2_PLACEMENT_3D(''," & ref(origin) & "," & ref(dirZ) & "," & ref(dirX) & ")")
                Dim rep = add("FACETED_BREP_SHAPE_REPRESENTATION('',(" & ref(axis) & "," & ref(brep) & ")," & ref(ctx) & ")")
                unused = add("SHAPE_DEFINITION_REPRESENTATION(" & ref(ps) & "," & ref(rep) & ")")
                writer.WriteLine("ENDSEC;")
                writer.WriteLine("END-ISO-10303-21;")
            End Using
        End Sub
    End Class
End Namespace
