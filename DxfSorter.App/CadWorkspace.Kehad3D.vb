Imports System.Collections.Generic
Imports System.Linq
Imports CADability
Imports CADability.GeoObject

' 1.40.0: üldiste kehade liitmine, lahutamine ja ühisosa sammudena. CADability enda käsk ei teinud midagi (ega öelnud midagi), kui kaht
' keha ei olnud enne valitud; siin küsitakse need ükshaaval ja põhjus on käsureal näha.
Partial Friend NotInheritable Class CadWorkspace

    Private Enum Merging
        Unite
        Subtract
        Common
    End Enum

    Private Shared Function IsSolidHit(hit As SceneHit) As Boolean
        Return hit.Found AndAlso TypeOf hit.Item Is Solid
    End Function

    Private Iterator Function StepsCombine(kind As Merging) As IEnumerable(Of CadStep)
        Const refusal = "Siin ei ole tavalist keha. Lehtdetailist saab keha nupuga Leht kehaks."
        Do
            If SceneItems().OfType(Of Solid)().Count() < 2 Then
                Say("Mudelis peab olema vähemalt kaks tavalist keha.")
                Return
            End If
            Dim pick As New CadStep With {.Prompt = {"Klõpsa esimest keha.", "Klõpsa keha, millest lõigatakse.", "Klõpsa esimest keha."}(CInt(kind)), .WantsPlace = AddressOf IsSolidHit, .Refusal = refusal}
            Yield pick
            Dim first = DirectCast(pick.Target.Item, Solid)
            scenePicked.Clear()
            scenePicked.AddRange(SceneOf(first).Pieces)
            Dim other As New CadStep With {.Prompt = {"Klõpsa keha, mis sellega liidetakse.", "Klõpsa keha, mis välja lõigatakse (see kaob).", "Klõpsa teist keha: alles jääb ühine osa."}(CInt(kind)), .Holds = True, .Refusal = refusal,
                .WantsPlace = Function(hit) IsSolidHit(hit) AndAlso hit.Item IsNot first}
            Yield other
            scenePicked.Clear()
            Dim second = DirectCast(other.Target.Item, Solid)
            Dim made As Solid() = Nothing
            Try
                Select Case kind
                    Case Merging.Unite
                        Dim whole = Solid.Unite(first, second)
                        made = If(whole Is Nothing, Array.Empty(Of Solid)(), {whole})
                    Case Merging.Subtract : made = Solid.Subtract(first, second)
                    Case Else : made = Solid.Intersect(first, second)
                End Select
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Joonestus 3D: kehade liitmine", ex.Message)
            End Try
            If made Is Nothing OrElse made.Length = 0 Then
                Say(If(kind = Merging.Unite, "Neid kehi ei saanud liita: need peavad kattuma või kokku puutuma.", "Nendel kehadel ei ole ühist osa."))
                Continue Do
            End If
            AsOneStep(Sub()
                          DrawingModel.Remove(first)
                          DrawingModel.Remove(second)
                          For Each body In made
                              body.CopyAttributes(first)
                              DrawingModel.Add(body)
                          Next
                      End Sub)
            sceneHover = Nothing
            RefreshMarks()
        Loop
    End Function
End Class
