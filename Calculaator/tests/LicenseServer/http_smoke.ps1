param([string]$TestBase="http://127.0.0.1:15088")
$ErrorActionPreference="Stop"
if(!([uri]$TestBase).IsLoopback){throw "Run only against an isolated local test service."}
$pageResult=Invoke-WebRequest ($TestBase+"/index.html")
if($pageResult.StatusCode -ne 200 -or !$pageResult.Content.Contains("Litsentsid ühes kohas.")){throw "Web interface missing"}
if(!$pageResult.Headers["Content-Security-Policy"]){throw "CSP missing"}
foreach($route in @("/licenses/history","/licenses/devices","/owner/status","/activation/requests","/vault/backup","/vault/public-key")){
    try{Invoke-RestMethod ($TestBase+$route);throw "Unauthenticated access accepted"}catch{if([int]$_.Exception.Response.StatusCode -ne 401){throw}}
}
$fixtureBody=@{email="fixture@example.com";device=("A"*64);note="Isolated HTTP fixture"}|ConvertTo-Json
$fixtureRequest=Invoke-RestMethod ($TestBase+"/activation/request") -Method Post -ContentType application/json -Body $fixtureBody -Headers @{Origin=$TestBase}
if($fixtureRequest.state -ne "pending" -or $fixtureRequest.pollToken.Length -ne 64){throw "Request failed"}
$fixtureStatus=Invoke-RestMethod ($TestBase+"/activation/status") -Method Post -ContentType application/json -Body (@{id=$fixtureRequest.id;pollToken=$fixtureRequest.pollToken}|ConvertTo-Json) -Headers @{Origin=$TestBase}
if($fixtureStatus.state -ne "pending" -or $fixtureStatus.token){throw "Pending status failed"}
try{Invoke-RestMethod ($TestBase+"/activation/status") -Method Post -ContentType application/json -Body (@{id=$fixtureRequest.id;pollToken=("0"*64)}|ConvertTo-Json);throw "Wrong secret accepted"}catch{if([int]$_.Exception.Response.StatusCode -ne 404){throw}}
try{Invoke-RestMethod ($TestBase+"/activation/approve") -Method Post -ContentType application/json -Body (@{id=$fixtureRequest.id;expires="2027-01-01T00:00:00Z"}|ConvertTo-Json);throw "Anonymous approval accepted"}catch{if([int]$_.Exception.Response.StatusCode -ne 401){throw}}
try{Invoke-RestMethod ($TestBase+"/activation/request") -Method Post -ContentType application/json -Body $fixtureBody -Headers @{Origin="https://untrusted.example.com"};throw "Foreign origin accepted"}catch{if([int]$_.Exception.Response.StatusCode -ne 403){throw}}
"PASS: HTML, CSP, protected owner routes, submission, secret-protected polling, approval protection and origin rejection."
