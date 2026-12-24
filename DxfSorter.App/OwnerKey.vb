Imports System.Security.Cryptography
Imports System.Text

' 1.29.0 (kasutaja 24.12.2026: "litsentsi saan ainult mina taastada (jyri.vahter@hotmail.com), mitte keegi teine – sisse ehitatud
' peab olema"): omaniku võti. ECDSA P-256 võtmepaar: salajane pool on parooliga krüptitud failis ainult omaniku käes (PKCS#8,
' AES-256, PBKDF2-SHA256), avalik pool läheb NAS-i paketti (DxfSorter.Web\wwwroot\omanik.pub). NAS annab väljakutse, omanik
' allkirjastab selle siin ja NAS kontrollib allkirja avaliku poolega (auth.php: require_owner_proof). Salajane võti ei liigu
' arvutist kuhugi. Sama võtmega allkirjastatakse edaspidi programmi litsents.
Friend Module OwnerKey
    ''' <summary>Allkirjastatava teksti algus – peab olema sama mis NAS-is (auth.php OWNER_SIGN_PREFIX).</summary>
    Public Const SignPrefix As String = "Lehemeister omaniku kinnitus v1" & vbLf
    Public Const PrivateFileName As String = "Lehemeistri-omaniku-voti.pem"
    Public Const PublicFileName As String = "omanik.pub"
    ''' <summary>Võtmefaili parooli vähim pikkus: fail võib olla ka jagatud kaustas, seega peab parool vastu pidama.</summary>
    Public Const MinPassword As Integer = 12
    Private Const Rounds As Integer = 600000

    Public NotInheritable Class OwnerKeyException
        Inherits Exception
        Public Sub New(message As String)
            MyBase.New(message)
        End Sub
    End Class

    ''' <summary>Uus võtmepaar: parooliga krüptitud salajane pool ja avalik pool (mõlemad PEM-tekstina).</summary>
    Public Function Create(password As String) As (PrivatePem As String, PublicPem As String)
        If password Is Nothing OrElse password.Length < MinPassword Then Throw New OwnerKeyException("Võtmefaili parool peab olema vähemalt " & MinPassword.ToString() & " märki.")
        Try
            Using pair = ECDsa.Create(ECCurve.NamedCurves.nistP256)
                Dim protection As New PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, Rounds)
                Return (pair.ExportEncryptedPkcs8PrivateKeyPem(password.AsSpan(), protection), pair.ExportSubjectPublicKeyInfoPem())
            End Using
        Catch ex As CryptographicException
            Throw New OwnerKeyException("Võtit ei saanud selles arvutis luua (Windowsi krüptoteenus vastas veaga): " & ex.Message)
        End Try
    End Function

    ''' <summary>Võtmefaili avalik pool (kui omanik.pub on vaja uuesti salvestada).</summary>
    Public Function PublicPemOf(privatePem As String, password As String) As String
        Using pair = Open(privatePem, password)
            Try
                Return pair.ExportSubjectPublicKeyInfoPem()
            Catch ex As CryptographicException
                Throw New OwnerKeyException("Avalikku poolt ei saanud võtmefailist lugeda: " & ex.Message)
            End Try
        End Using
    End Function

    ''' <summary>Väljakutse puhtal kujul (40 kuueteistkümnendmärki väiketähtedega) või tühi, kui see ei ole väljakutse.
    ''' NAS-i leht näitab seda neljaste rühmadena suurtähtedega; tühikud ja tähesuurus ei loe.</summary>
    Public Function CleanChallenge(text As String) As String
        Dim clean As New StringBuilder()
        For Each ch In If(text, "")
            If Uri.IsHexDigit(ch) Then
                clean.Append(Char.ToLowerInvariant(ch))
            ElseIf Not Char.IsWhiteSpace(ch) AndAlso ch <> "-"c Then
                Return ""
            End If
        Next
        Return If(clean.Length = 40, clean.ToString(), "")
    End Function

    ''' <summary>NAS-i väljakutse allkiri (ECDSA P-256 + SHA-256, DER, base64) – kleebitakse NAS-i lehele.</summary>
    Public Function Sign(privatePem As String, password As String, challenge As String) As String
        Dim clean = CleanChallenge(challenge)
        If clean = "" Then Throw New OwnerKeyException("Väljakutse peab olema 40 märki (numbrid 0–9 ja tähed A–F). Kopeeri see NAS-i lehelt uuesti.")
        Using pair = Open(privatePem, password)
            Try
                Return Convert.ToBase64String(pair.SignData(Encoding.UTF8.GetBytes(SignPrefix & clean), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            Catch ex As CryptographicException
                Throw New OwnerKeyException("Allkirja ei saanud anda (Windowsi krüptoteenus vastas veaga): " & ex.Message)
            End Try
        End Using
    End Function

    ''' <summary>Kas allkiri sobib avaliku poolega (enesekontroll pärast võtme loomist; sama kontrolli teeb NAS).</summary>
    Public Function Verify(publicPem As String, challenge As String, signature As String) As Boolean
        Dim clean = CleanChallenge(challenge)
        If clean = "" Then Return False
        Try
            Using pair = ECDsa.Create()
                pair.ImportFromPem(publicPem.AsSpan())
                Return pair.VerifyData(Encoding.UTF8.GetBytes(SignPrefix & clean), Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
            End Using
        Catch ex As Exception When TypeOf ex Is CryptographicException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is FormatException
            Return False
        End Try
    End Function

    ''' <summary>Enesekontroll ilma aknata (--omanik-kontroll kaust): loob võtme, allkirjastab väljakutse, kontrollib allkirja ja kirjutab
    ''' kausta näidisfailid, millega NAS-i pool (PHP openssl_verify) saab sama allkirja kontrollida. Tagastab veateksti või tühja.</summary>
    Public Function RunCheck(folder As String) As String
        IO.Directory.CreateDirectory(folder)
        Dim password = "kontrolli-parool-123"
        Dim challenge = "0123456789abcdef0123456789abcdef01234567"
        Dim created = Create(password)
        Dim signature = Sign(created.PrivatePem, password, "0123 4567 89AB CDEF 0123 4567 89AB CDEF 0123 4567")
        If Not Verify(created.PublicPem, challenge, signature) Then Return "Õige allkiri ei läbinud kontrolli."
        If Verify(created.PublicPem, challenge.Replace("0"c, "1"c), signature) Then Return "Teise väljakutse allkiri läbis kontrolli."
        If Verify(Create(password).PublicPem, challenge, signature) Then Return "Võõra võtmega läbis kontroll."
        If PublicPemOf(created.PrivatePem, password).Trim() <> created.PublicPem.Trim() Then Return "Võtmefaili avalik pool ei ole sama."
        Try
            Sign(created.PrivatePem, "vale-parool-12345", challenge)
            Return "Vale parooliga sai allkirjastada."
        Catch ex As OwnerKeyException
        End Try
        If created.PrivatePem.Contains("BEGIN ENCRYPTED PRIVATE KEY", StringComparison.Ordinal) = False Then Return "Võtmefail ei ole krüptitud."
        If CleanChallenge("xyz") <> "" OrElse CleanChallenge(challenge & "0") <> "" Then Return "Vigane väljakutse võeti vastu."
        IO.File.WriteAllText(IO.Path.Combine(folder, PrivateFileName), created.PrivatePem, New UTF8Encoding(False))
        IO.File.WriteAllText(IO.Path.Combine(folder, PublicFileName), created.PublicPem.Trim() & vbLf, New UTF8Encoding(False))
        IO.File.WriteAllText(IO.Path.Combine(folder, "valjakutse.txt"), challenge, New UTF8Encoding(False))
        IO.File.WriteAllText(IO.Path.Combine(folder, "allkiri.txt"), signature, New UTF8Encoding(False))
        Return ""
    End Function

    Private Function Open(privatePem As String, password As String) As ECDsa
        Dim pair = ECDsa.Create()
        Try
            pair.ImportFromEncryptedPem(If(privatePem, "").AsSpan(), If(password, "").AsSpan())
            If pair.KeySize <> 256 Then Throw New CryptographicException("Vale võtme pikkus.")
            Return pair
        Catch ex As Exception When TypeOf ex Is CryptographicException OrElse TypeOf ex Is ArgumentException
            pair.Dispose()
            Throw New OwnerKeyException("Võtmefaili ei saanud avada: vale parool või fail ei ole Lehemeistri omaniku võti.")
        End Try
    End Function
End Module
