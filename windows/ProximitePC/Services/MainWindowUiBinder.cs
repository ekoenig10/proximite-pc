using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ProximitePC.ViewModels;

namespace ProximitePC.Services;

/// <summary>Applique le ViewModel aux contrôles nommés de MainWindow.</summary>
public static class MainWindowUiBinder
{
    public static void ApplyStatus(
        MainWindowViewModel vm,
        TextBlock stateText,
        TextBlock detailText,
        TextBlock scannerText,
        System.Windows.Shapes.Ellipse stateDot,
        TextBlock stSignal,
        TextBlock stStability,
        TextBlock stLockCountdown,
        TextBlock stRate,
        TextBlock stLast,
        TextBlock stMinMax,
        TextBlock stMean,
        TextBlock stSlope,
        TextBlock stConfirm,
        TextBlock stAuth,
        System.Windows.Shapes.Ellipse authIcon,
        TextBlock stSource,
        TextBlock stSilence,
        TextBlock stRejects,
        TextBlock stDevices,
        TextBlock stTotal)
    {
        stateText.Text = vm.StateText;
        stateText.Foreground = vm.StateForeground;
        stateDot.Fill = vm.StateDotFill;
        detailText.Text = vm.DetailText;
        scannerText.Text = vm.ScannerText;
        scannerText.Foreground = vm.ScannerForeground;
        stSignal.Text = vm.StSignal;
        stStability.Text = vm.StStability;
        stLockCountdown.Text = vm.StLockCountdown;
        stRate.Text = vm.StRate;
        stLast.Text = vm.StLast;
        stMinMax.Text = vm.StMinMax;
        stMean.Text = vm.StMean;
        stSlope.Text = vm.StSlope;
        stConfirm.Text = vm.StConfirm;
        stAuth.Text = vm.StAuth;
        if (vm.StAuthUseDefaultForeground)
            stAuth.ClearValue(TextBlock.ForegroundProperty);
        authIcon.Fill = vm.AuthIconFill;
        stSource.Text = vm.StSource;
        stSilence.Text = vm.StSilence;
        stRejects.Text = vm.StRejects;
        stDevices.Text = vm.StDevices;
        stTotal.Text = vm.StTotal;
    }

    public static void ApplyThresholdForm(ThresholdFormTexts form,
        TextBox tbEntree, TextBox tbSortie, TextBox tbLoin, TextBox tbConfirmLoin,
        TextBox tbConfirmTend, TextBox tbFenetre, TextBox tbPerdu, TextBox tbPente)
    {
        tbEntree.Text = form.Entree;
        tbSortie.Text = form.Sortie;
        tbLoin.Text = form.Loin;
        tbConfirmLoin.Text = form.ConfirmLoin;
        tbConfirmTend.Text = form.ConfirmTend;
        tbFenetre.Text = form.Fenetre;
        tbPerdu.Text = form.Perdu;
        tbPente.Text = form.Pente;
    }

    public static ThresholdFormTexts ReadThresholdForm(
        TextBox tbEntree, TextBox tbSortie, TextBox tbLoin, TextBox tbConfirmLoin,
        TextBox tbConfirmTend, TextBox tbFenetre, TextBox tbPerdu, TextBox tbPente) =>
        new(tbEntree.Text, tbSortie.Text, tbLoin.Text, tbConfirmLoin.Text,
            tbConfirmTend.Text, tbFenetre.Text, tbPerdu.Text, tbPente.Text);

    public static void ApplyUpdatePanel(UpdatePanelState state, Button updateButton, TextBlock versionText)
    {
        updateButton.IsEnabled = state.UpdateButtonEnabled;
        updateButton.ToolTip = state.UpdateButtonToolTip;
        versionText.Text = state.VersionText;
    }
}