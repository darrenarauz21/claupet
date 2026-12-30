using Avalonia.Controls;

namespace Claupet;

/// <summary>
/// Con teléfonos vinculados, cerrar la ventana (la X) deja Claupet Console en segundo plano: las sesiones siguen y se
/// atienden desde el teléfono. Vuelve al abrirla de nuevo (la bandeja, el acceso directo) y se cierra con «Salir» en la
/// bandeja. Sin teléfonos, la X la cierra como siempre.
/// </summary>
sealed partial class ConsoleWindow
{
    /// <summary>
    /// _background: se cerró la ventana y sigue en segundo plano (no basta con mirar si se ve: al abrirse tampoco se ve
    /// todavía). _leaving: se está cerrando de verdad, no va al segundo plano.
    /// </summary>
    bool _background = ConsoleApp.InBackground, _leaving;

    /// <summary>
    /// Si la persona cerró la ventana y hay teléfonos, se esconde en vez de cerrarse. Sin la bandeja no: nadie la
    /// atendería ni habría por dónde salir.
    /// </summary>
    bool ToBackground(WindowClosingEventArgs e)
    {
        if (!_phone || !_connected || e.CloseReason != WindowCloseReason.WindowClosing) return false;
        e.Cancel = true;
        _background = true;
        Hide();
        return true;
    }

    /// <summary>Se cierra si estaba en segundo plano. Si algo trabaja o falta guardar, vuelve a la vista para preguntar.</summary>
    void LeaveBackground()
    {
        if (!_background) return;
        if (_terminal.WorkingCount > 0 || _editor.HasUnsaved) BringToFront();
        _leaving = true;
        Close();
    }
}
