@echo off
REM ============================================================
REM  Redireciona o IP oficial do Warspear (152.233.19.169:15103)
REM  para o emulador local (127.0.0.1:15103), sem patchar o exe.
REM
REM  PRE-REQUISITO (uma vez): instalar a "Microsoft KM-TEST Loopback
REM  Adapter" e nomea-la como "LB" (ou mude LB_IFACE abaixo):
REM    devmgmt.msc -> Acao -> Adicionar hardware legado ->
REM    Instalar manualmente -> Adaptadores de rede -> Microsoft ->
REM    Microsoft KM-TEST Loopback Adapter. Renomeie para "LB".
REM
REM  USO: rode como ADMINISTRADOR (clique direito -> Executar como adm)
REM       1 = ativar redirect | 2 = desativar | 0 = sair
REM ============================================================
setlocal EnableExtensions

set "OFFICIAL_IP=79.127.137.247"
set "OFFICIAL_PORT=15103"
set "LOCAL_IP=127.0.0.1"
set "LB_IFACE=LB"

REM --- checa admin ---
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo.
    echo  [!] Precisa de ADMINISTRADOR.
    echo      Clique direito -> "Executar como administrador".
    echo.
    pause
    exit /b 1
)

REM garante que o servico IP Helper (portproxy) esteja ativo
sc config iphlpsvc start= auto >nul 2>&1
net start iphlpsvc >nul 2>&1

echo.
echo  ============================================
echo   Warspear -> localhost redirect
echo  ============================================
echo   1 = ATIVAR  (%OFFICIAL_IP%:%OFFICIAL_PORT% -> %LOCAL_IP%:%OFFICIAL_PORT%)
echo   2 = DESATIVAR
echo   0 = Sair
echo.
set /p CHOICE=Escolha (1/2/0):

if "%CHOICE%"=="1" goto :activate
if "%CHOICE%"=="2" goto :deactivate
goto :eof

:activate
    echo.
    echo  [*] Adicionando %OFFICIAL_IP% na placa loopback "%LB_IFACE%"...
    netsh interface ipv4 add address "%LB_IFACE%" %OFFICIAL_IP% 255.255.255.255 >nul 2>&1
    if %errorlevel% neq 0 (
        echo  [!] Falhou ao add o IP na placa "%LB_IFACE%".
        echo      Confira se a KM-TEST Loopback Adapter existe e chama "%LB_IFACE%".
        echo      (renomeie na Conexoes de Rede ou mude LB_IFACE no topo deste bat)
        pause
        goto :eof
    )

    echo  [*] Criando portproxy %OFFICIAL_IP%:%OFFICIAL_PORT% -> %LOCAL_IP%:%OFFICIAL_PORT%...
    netsh interface portproxy add v4tov4 ^
        listenport=%OFFICIAL_PORT% listenaddress=%OFFICIAL_IP% ^
        connectport=%OFFICIAL_PORT% connectaddress=%LOCAL_IP%

    echo  [*] Liberando firewall (entrada TCP %OFFICIAL_PORT%)...
    netsh advfirewall firewall delete rule name="WS-PRIV" >nul 2>&1
    netsh advfirewall firewall add rule name="WS-PRIV" dir=in action=allow protocol=TCP localport=%OFFICIAL_PORT% >nul 2>&1

    echo.
    echo  [+] REDIRECT ATIVADO. Rode o server.py e abra o jogo.
    echo      Para voltar ao normal, rode de novo e escolha 2.
    echo.
    pause
    goto :eof

:deactivate
    echo.
    echo  [*] Removendo portproxy...
    netsh interface portproxy delete v4tov4 listenport=%OFFICIAL_PORT% listenaddress=%OFFICIAL_IP% >nul 2>&1

    echo  [*] Removendo IP da loopback...
    netsh interface ipv4 delete address "%LB_IFACE%" %OFFICIAL_IP% >nul 2>&1

    echo  [*] Removendo regra de firewall...
    netsh advfirewall firewall delete rule name="WS-PRIV" >nul 2>&1

    echo.
    echo  [+] REDIRECT DESATIVADO. Jogo volta a falar com o servidor oficial.
    echo.
    pause
    goto :eof
