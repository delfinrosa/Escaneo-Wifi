using Escaneo_Wifi.Models;
using Microsoft.Maui.Controls.PlatformConfiguration;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Input;

namespace Escaneo_Wifi
{
    public partial class MainPage : TabbedPage
    {
        private bool _scanCompletado = false;
        ObservableCollection<Resultado> resultados = new ObservableCollection<Resultado>();
        CancellationTokenSource cts;
        private string pingInterno;
        public MainPage()
        {
            InitializeComponent();
            cvResultados.ItemsSource = resultados;
            lblLocalIp.Text = "IP local: ...";
            _ = MostrarIpLocal();
            modoPicker.SelectedIndexChanged += ModoPicker_Changed;
        }
        protected override void OnCurrentPageChanged()
        {
            base.OnCurrentPageChanged();

            if (CurrentPage == PingInternoPage)
            {
                panelNoEscaneado.IsVisible = !_scanCompletado;
                panelEscaneado.IsVisible = _scanCompletado;

                if (_scanCompletado)
                {
                    lstDispositivos.ItemsSource = resultados;
                }
            }
        }

        #region INICIO
        
         /// <summary>
         /// Metodos
         /// </summary>
        private async Task MostrarIpLocal()
        {
            var ip = GetLocalIPv4();
            if (ip != null)
                lblLocalIp.Text = $"IP local: {ip}";
            else
                lblLocalIp.Text = "IP local: no encontrada";
        }
        private string GetLocalIPv4()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    var ipProps = ni.GetIPProperties();
                    var unicast = ipProps.UnicastAddresses
                        .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);

                    if (unicast != null)
                        return unicast.Address.ToString();
                }

                // Fallback
                var host = Dns.GetHostEntry(Dns.GetHostName());
                var addr = host.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                return addr?.ToString();
            }
            catch
            {
                return null;
            }
        }
        private async Task ScanIps()
        {
            try
            {
                btnScan.IsEnabled = false;
                btnCancelar.IsEnabled = true;
                resultados.Clear();
                activity.IsRunning = true;
                activity.IsVisible = true;
                lblStatus.Text = "Escaneando...";
                progressBar.Progress = 0;
                progressBar2.Progress = 0;

                cts = new CancellationTokenSource();

                var localIp = GetLocalIPv4();
                if (string.IsNullOrEmpty(localIp))
                {
                    await DisplayAlert("Error", "No se pudo obtener la IP local.", "OK");
                    return;
                }

                string[] octs = localIp.Split('.');
                if (octs.Length != 4)
                {
                    await DisplayAlert("Error", "Formato IP inesperado.", "OK");
                    return;
                }

                string subnetBase = $"{octs[0]}.{octs[1]}.{octs[2]}.";

                await ScanSubnetAsync(subnetBase, cts.Token).ConfigureAwait(false);

                _scanCompletado = true;
            }
            catch (OperationCanceledException)
            {
                lblStatus.Text = "Escaneo cancelado.";
            }
            catch (Exception ex)
            {
                await DisplayAlert("Error", $"Falló el escaneo: {ex.Message}", "OK");
            }
            finally
            {
                ResetUi();
            }
        }
        private void ResetUi()
        {
            btnScan.IsEnabled = true;
            btnCancelar.IsEnabled = false;
            activity.IsRunning = false;
            activity.IsVisible = false;
            lblStatus.Text = "Listo";
            progressBar.Progress = 0;
            progressBar2.Progress = 0;
        }
        private async Task<string> ObtenerMacDeArpAsync(string ip)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    using var proc = new System.Diagnostics.Process
                    {
                        StartInfo = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "arp",
                            Arguments = $"-a {ip}",
                            RedirectStandardOutput = true,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        }
                    };

                    proc.Start();
                    string salida = await proc.StandardOutput.ReadToEndAsync();
                    await proc.WaitForExitAsync();

                    var match = System.Text.RegularExpressions.Regex.Match(
                        salida,
                        @"([0-9A-Fa-f]{2}([-:])){5}[0-9A-Fa-f]{2}"
                    );

                    if (match.Success)
                        return match.Value;
                }
                else if (OperatingSystem.IsAndroid())
                {
                    try
                    {
                        // Intentamos leer la tabla ARP directamente desde el sistema de archivos de Linux
                        using (var reader = new StreamReader("/proc/net/arp"))
                        {
                            string line;
                            while ((line = await reader.ReadLineAsync()) != null)
                            {
                                if (line.Contains(ip))
                                {
                                    var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                                    if (parts.Length >= 4)
                                    {
                                        var mac = parts[3];
                                        if (System.Text.RegularExpressions.Regex.IsMatch(mac, @"([0-9A-Fa-f]{2}[:-]){5}([0-9A-Fa-f]{2})"))
                                        {
                                            return mac;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"No se pudo leer /proc/net/arp: {ex.Message}");
                    }
                }

                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error obteniendo MAC: {ex.Message}");
                return null;
            }
        }
        private async Task<string> ObtenerFabricantePorMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac))
                return null;

            try
            {
                using HttpClient client = new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(3);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");

                string url = $"https://api.macvendors.com/{Uri.EscapeDataString(mac)}";

                using var response = await client.GetAsync(url);
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsStringAsync();
                }

                Debug.WriteLine($"Error API: {response.StatusCode}");
                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error obteniendo fabricante: {ex.Message}");
                return null;
            }
        }
        private async Task<string> ObtenerHostNameAsync(string ip)
        {
            try
            {
                var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var entry = await Dns.GetHostEntryAsync(ip, cts.Token);
                return entry.HostName;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error obteniendo hostname: {ex.Message}");
                return null;
            }
        }
        private void RefrescarUI()
        {
            MainThread.BeginInvokeOnMainThread(() => {
                var temp = cvResultados.ItemsSource;
                cvResultados.ItemsSource = null;
                cvResultados.ItemsSource = temp;
            });
        }

        /// <summary>
        /// Botones
        /// </summary>
        /// 
        private async void BtnScan_Clicked(object sender, EventArgs e)
        {
            ScanIps();

        }
        private void OnCopyJsonClicked(object sender, EventArgs e)
        {
            if (sender is Button btn && btn.BindingContext is Resultado resultado)
            {
                // Serializar a JSON
                string json = System.Text.Json.JsonSerializer.Serialize(resultado,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

                // Copiar al portapapeles
                Application.Current.MainPage.DisplayAlert("Copiado", "Información en JSON copiada al portapapeles", "OK");
                Clipboard.SetTextAsync(json);
            }
        }
        private async void OnPortScanTapped(object sender, EventArgs e)
        {
            // Obtenemos el registro (Resultado) vinculado a este elemento
            if (sender is not Element el || el.BindingContext is not Resultado resultado) return;

            // Alternar visibilidad
            resultado.MostrandoPuertos = !resultado.MostrandoPuertos;

            // Si ya tiene puertos o se cerró, solo refrescamos y salimos
            if (!resultado.MostrandoPuertos || resultado.PuertosAbiertos.Count > 0)
            {
                RefrescarUI();
                return;
            }

            // Configuración del escaneo
            const int pInicio = 1;
            const int pFin = 10000; // Ajusta según necesites
            const int maxConcurrente = 100;

            resultado.EscaneandoPuertos = true;
            resultado.PuertosAbiertos.Clear();
            RefrescarUI();

            var sem = new SemaphoreSlim(maxConcurrente);
            int procesados = 0;
            var tareas = new List<Task>();

            try
            {
                for (int p = pInicio; p <= pFin; p++)
                {
                    await sem.WaitAsync();
                    int puertoActual = p;


                    tareas.Add(Task.Run(async () => {
                        try
                        {
                            using var tcp = new TcpClient();
                            // ConnectAsync con Timeout
                            var connectTask = tcp.ConnectAsync(resultado.Ip.Split(':')[0], puertoActual);
                            if (await Task.WhenAny(connectTask, Task.Delay(500)) == connectTask && tcp.Connected)
                            {

                                // Guardar en el registro específico
                                lock (resultado.PuertosAbiertos)
                                {
                                    if (!resultado.PuertosAbiertos.Contains(puertoActual))
                                        resultado.PuertosAbiertos.Add(puertoActual);
                                }
                            }
                        }
                        catch { }
                        finally
                        {
                            sem.Release();
                            int actual = Interlocked.Increment(ref procesados);

                            // Actualizar progreso en el objeto
                            if (actual % 50 == 0 || actual == pFin)
                            {
                                resultado.ProgresoPuertos = $"{actual}/{pFin}";
                                resultado.ProgresoEscaneo = (double)actual / pFin;

                                // Ordenar lista interna
                                lock (resultado.PuertosAbiertos)
                                {
                                    var ordenada = resultado.PuertosAbiertos.OrderBy(x => x).ToList();
                                    resultado.PuertosAbiertos.Clear();
                                    foreach (var item in ordenada) resultado.PuertosAbiertos.Add(item);
                                }
                                RefrescarUI();
                            }
                        }
                    }));
                }
                await Task.WhenAll(tareas);
            }
            finally
            {
                resultado.EscaneandoPuertos = false;
                RefrescarUI();
            }
        }
        private async Task ScanSubnetAsync(string subnetBase, CancellationToken token)
        {
            const int timeout = 10000;
            const int maxParallel = 25;
            var sem = new SemaphoreSlim(maxParallel);
            int total = 256;
            int done = 0;
            var tasks = new List<Task>();

            for (int i = 0; i < 256; i++)
            {
                if (token.IsCancellationRequested) break;

                await sem.WaitAsync(token);
                int j = i;

                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        string ip = subnetBase + j;
                        using var p = new Ping();
                        var reply = await p.SendPingAsync(ip, timeout);

                        if (reply.Status == IPStatus.Success)
                        {
                            string hostname = await ObtenerHostNameAsync(ip);
                            string mac = await ObtenerMacDeArpAsync(ip);
                            string fabricante = await ObtenerFabricantePorMac(mac);

                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                var nuevoResultado = new Resultado
                                {
                                    Ip = ip,
                                    Hostname = hostname,
                                    Mac = mac,
                                    Fabricante = fabricante,
                                    RoundtripMs = reply.RoundtripTime
                                };

                                // Solo añadir si al menos tiene información adicional
                                if (!string.IsNullOrEmpty(hostname) ||
                                    !string.IsNullOrEmpty(mac) ||
                                    !string.IsNullOrEmpty(fabricante))
                                {
                                    resultados.Add(nuevoResultado);
                                }
                                else
                                {
                                    // Opcional: Añadir solo con IP y Ping si lo prefieres
                                    resultados.Add(new Resultado
                                    {
                                        Ip = ip,
                                        RoundtripMs = reply.RoundtripTime
                                    });
                                }
                            });
                        }
                    }
                    catch (PingException pe)
                    {
                        Debug.WriteLine($"Error al hacer ping: {pe.Message}");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Error inesperado: {ex.Message}");
                    }
                    finally
                    {
                        Interlocked.Increment(ref done);
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            progressBar.Progress = (double)done / total;
                            progressBar2.Progress = (double)done / total;
                            lblStatus.Text = $"Completado {done}/{total}";
                        });
                        sem.Release();
                    }
                }, token));
            }

            try
            {
                await Task.WhenAll(tasks.Where(t => t != null));
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine("Escaneo cancelado por el usuario");
            }
        }
        private void BtnCancelar_Clicked(object sender, EventArgs e)
        {
            cts?.Cancel();
        }

        #endregion

        #region IP-INTERNO



        private void OnDispositivoSelected(object sender, SelectionChangedEventArgs e)
        {
            // Nota: En versiones recientes de Xamarin.Forms, SelectedItemChangedEventArgs cambió a SelectionChangedEventArgs
            if (lstDispositivos.SelectedItem == null) return;

            if (lstDispositivos.SelectedItem is Resultado dispositivo)
            {
                txtPuerto.Text = ""; // Resetear campo de puerto
                lblPingInterno.IsVisible = true;
                lblPingInterno.Text = $"{dispositivo.Ip}";
                pingInterno = dispositivo.Ip;

                // Opcional: Deseleccionar después de procesar
                Device.BeginInvokeOnMainThread(() => lstDispositivos.SelectedItem = null);
            }
        }


        private async void EscaneoIpsClickedAsync(object sender, EventArgs e)
        {
            // Deshabilitar botón durante el escaneo
            ((Button)sender).IsEnabled = false;

            try
            {
                // Ejecutar el escaneo
                await ScanIps();
            }
            finally
            {
                // Actualizar UI según resultados
                panelNoEscaneado.IsVisible = !_scanCompletado;
                panelEscaneado.IsVisible = _scanCompletado;
                lstDispositivos.ItemsSource = resultados;

                // Rehabilitar botón
                ((Button)sender).IsEnabled = true;
            }
        }



        private async void BtnPingPuerto_Clicked(object sender, EventArgs e)
        {
            if (pingInterno == "")
            {
                await DisplayAlert("Error", "Selecciona un dispositivo primero", "OK");
                return;
            }

            if (!int.TryParse(txtPuerto.Text, out int puerto) || puerto < 1 || puerto > 65535)
            {
                await DisplayAlert("Error", "Ingresa un número de puerto válido (1-65535)", "OK");
                return;
            }

            // Actualizar UI antes de comenzar
            UpdateScanUI(pingInterno, puerto, "Escaneando...", Colors.Orange);

            try
            {
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();

                using var client = new TcpClient();
                var task = client.ConnectAsync(pingInterno, puerto);

                if (await Task.WhenAny(task, Task.Delay(3000)) == task)
                {
                    stopwatch.Stop();
                    var servicio = GetServiceName(puerto);

                    UpdateScanUI(pingInterno, puerto,
                                $"PUERTO ABIERTO - Servicio: {servicio}",
                                Colors.Green,
                                stopwatch.ElapsedMilliseconds);
                    // Construyes la URL con la IP y el puerto
                    string url = $"http://{pingInterno}:{puerto}/";

                    // Asignas al WebView
                    navegadorWeb.Source = url;

                    frameWeb.IsVisible = true;   

                }
                else
                {
                    stopwatch.Stop();
                    UpdateScanUI(pingInterno, puerto,
                                "PUERTO CERRADO",
                                Colors.Red,
                                stopwatch.ElapsedMilliseconds);

                    frameWeb.IsVisible = false;   

                }
            }
            catch (Exception ex)
            {
                UpdateScanUI(pingInterno, puerto,
                            $"Error: {ex.Message}",
                            Colors.Red);
            }
        }

        private void UpdateScanUI(string dispositivo, int puerto, string estado, Color colorEstado, long? tiempoMs = null)
        {
            Device.BeginInvokeOnMainThread(() =>
            {

                // Actualizar resultados
                lblEstado.Text = estado;
                lblEstado.TextColor = colorEstado;
                lblIp.Text = dispositivo;
                lblPuerto.Text = puerto.ToString();
                lblServicio.Text = GetServiceName(puerto);
                lblTiempo.Text = tiempoMs.HasValue ? $"{tiempoMs} ms" : "N/A";
            });
        }

        private string GetServiceName(int port)
        {
return port switch
{
    20 => "FTP (Data)",
    21 => "FTP (Control)",
    22 => "SSH",
    23 => "Telnet",
    25 => "SMTP",
    53 => "DNS",
    67 => "DHCP (Server)",
    68 => "DHCP (Client)",
    69 => "TFTP",
    80 => "HTTP",
    110 => "POP3",
    123 => "NTP",
    137 => "NetBIOS Name Service",
    138 => "NetBIOS Datagram Service",
    139 => "NetBIOS Session Service",
    143 => "IMAP",
    161 => "SNMP",
    162 => "SNMP Trap",
    389 => "LDAP",
    443 => "HTTPS",
    445 => "SMB / Windows File Sharing",
    465 => "SMTP over SSL",
    993 => "IMAP over SSL",
    995 => "POP3 over SSL",
    1080 => "SOCKS Proxy",
    1433 => "SQL Server",
    1521 => "Oracle DB",
    3306 => "MySQL",
    3389 => "RDP",
    5432 => "PostgreSQL",
    5900 => "VNC",
    6379 => "Redis",
    8080 => "HTTP Alternate / Proxy",
    8443 => "HTTPS Alternate",
    _ => "Desconocido"
};

        }

        // Abrir en Chrome (o navegador predeterminado)
        private async void BtnVerEnNavegador_Clicked(object sender, EventArgs e)
        {
            try
            {
                string url = string.Empty;

                if (navegadorWeb.Source is UrlWebViewSource webSource)
                    url = webSource.Url;

                if (!string.IsNullOrEmpty(url))
                {
                    // extraer host (IP o dominio)
                    var uri = new Uri(url);
                    string ip = uri.Host;
                    await Launcher.Default.OpenAsync(url);
                }
                else
                {
                    await DisplayAlert("Error", "No hay URL cargada", "OK");
                }
            }
            catch (Exception ex)
            {
                await DisplayAlert("Error", ex.Message, "OK");
            }
        }

        // Copiar IP al portapapeles
        private async void BtnCopiarIp_Clicked(object sender, EventArgs e)
        {
            try
            {
                string url = string.Empty;

                if (navegadorWeb.Source is UrlWebViewSource webSource)
                    url = webSource.Url;

                if (!string.IsNullOrEmpty(url))
                {
                    // extraer host (IP o dominio)
                    var uri = new Uri(url);
                    string ip = uri.Host;   // si quieres solo la IP
                                            // string ip = uri.Authority; // si quieres IP + puerto

                    await Clipboard.Default.SetTextAsync(ip);
                    await DisplayAlert("Copiado", $"IP {ip} copiada al portapapeles", "OK");
                }
                else
                {
                    await DisplayAlert("Error", "No hay URL cargada", "OK");
                }
            }
            catch (Exception ex)
            {
                await DisplayAlert("Error", ex.Message, "OK");
            }
        }


        #endregion

        #region IP-EXTERNO



        private void ModoPicker_Changed(object sender, EventArgs e)
        {
            bool esDominio = (modoPicker.SelectedIndex == 1);
            ipPanel.IsVisible = !esDominio;
            dominioPanel.IsVisible = esDominio;
        }

        private void PuertoSwitch_Toggled(object sender, ToggledEventArgs e)
        {
            puertoEntry.IsVisible = e.Value;
        }

        private async void EjecutarPing_Clicked(object sender, EventArgs e)
        {
            if (IsBusy) return;
            IsBusy = true;
            ((Button)sender).IsEnabled = false;

            try
            {
                string destino = (modoPicker.SelectedIndex == 0)
                    ? $"{ipOcteto1.Text}.{ipOcteto2.Text}.{ipOcteto3.Text}.{ipOcteto4.Text}"
                    : dominioEntry.Text;

                if (string.IsNullOrWhiteSpace(destino))
                {
                    resultadosLabel.Text = "⚠️ Ingresa un destino válido";
                    return;
                }

                resultadosLabel.Text = $"Probando {destino}...\n\n";

                // Resolver dominio a IP si es necesario
                string ip = destino;
                if (modoPicker.SelectedIndex == 1)
                {
                    ip = await ResolverDominioAsync(destino);
                    if (ip == null)
                    {
                        resultadosLabel.Text += "❌ No se pudo resolver el dominio";
                        return;
                    }
                    resultadosLabel.Text += $"Resuelto a: {ip}\n";
                }

                // 1. Ping ICMP
                await RealizarPingAsync(ip);

                // 2. Prueba de puerto TCP (opcional)
                if (puertoSwitch.IsToggled && !string.IsNullOrWhiteSpace(puertoEntry.Text))
                {
                    if (int.TryParse(puertoEntry.Text, out int puerto))
                    {
                        await ProbarPuertoTcpAsync(ip, puerto);
                    }
                    else
                    {
                        resultadosLabel.Text += "⚠️ Puerto inválido\n";
                    }
                }
            }
            catch (Exception ex)
            {
                resultadosLabel.Text += $"❌ Error: {ex.Message}\n";
            }
            finally
            {
                IsBusy = false;
                ((Button)sender).IsEnabled = true;
            }
        }

        private async Task<string> ResolverDominioAsync(string dominio)
        {
            try
            {
                var addresses = await System.Net.Dns.GetHostAddressesAsync(dominio);
                return addresses.Length > 0 ? addresses[0].ToString() : null;
            }
            catch
            {
                return null;
            }
        }

        private async Task RealizarPingAsync(string ip)
        {
            try
            {
                var ping = new Ping();
                for (int i = 0; i < 4; i++)
                {
                    var reply = await ping.SendPingAsync(ip, 1000);
                    Device.BeginInvokeOnMainThread(() =>
                    {
                        resultadosLabel.Text += $"Ping #{i + 1}: ";
                        if (reply.Status == IPStatus.Success)
                        {
                            resultadosLabel.Text += $"Tiempo={reply.RoundtripTime}ms\n";
                        }
                        else
                        {
                            resultadosLabel.Text += $"Error: {reply.Status}\n";
                        }
                    });
                    await Task.Delay(1000);
                }
            }
            catch (Exception ex)
            {
                Device.BeginInvokeOnMainThread(() =>
                {
                    resultadosLabel.Text += $"❌ Ping falló: {ex.Message}\n";
                });
            }
        }

        private async Task ProbarPuertoTcpAsync(string ip, int puerto)
        {
            Device.BeginInvokeOnMainThread(() =>
            {
                resultadosLabel.Text += $"\nProbando puerto {puerto}...\n";
            });

            using (var cliente = new TcpClient())
            {
                try
                {
                    await cliente.ConnectAsync(ip, puerto);
                    Device.BeginInvokeOnMainThread(() =>
                    {
                        resultadosLabel.Text += $"✅ Puerto {puerto} abierto\n";
                    });
                }
                catch (Exception ex)
                {
                    Device.BeginInvokeOnMainThread(() =>
                    {
                        resultadosLabel.Text += $"❌ Puerto {puerto} cerrado/bloqueado: {ex.Message}\n";
                    });
                }
            }
        }
        #endregion


    }


}
