using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using StarterNG.Application;
using StarterNG.Domain.Settings;
using StarterNG.Infrastructure;

namespace StarterNG.Views;

// The OpenAL Soft options of the sound category. The lists of devices, HRTF data sets and
// resamplers come from the simulator's own OpenAL library, read in the background; until then,
// and where the library cannot say, a list holds the library's choice and the value of the file.
public partial class Settings
{
    private async Task ReadAudioChoicesAsync()
    {
        string root = AppServices.Current.Paths.Root;
        try
        {
            AudioChoices choices = await Task.Run(() => OpenAlProbe.Read(root));
            // Adding items leaves the selection alone, so this marks nothing as changed.
            AddNames(AudioDeviceCb, choices.Devices, AudioNames.FitsTheFile);
            AddNames(AudioHrtfProfileCb, choices.HrtfProfiles, AudioNames.FitsAsPlainAscii);
            AddNames(AudioResamplerCb, choices.Resamplers, AudioNames.FitsAsPlainAscii);
        }
        catch (Exception ex)
        {
            // The lists stay with the library's choice and the value of the file.
            Diagnostics.Log("OpenAL choices", ex);
        }
    }

    private static void AddNames(ComboBox cb, IReadOnlyList<string> names, Func<string, bool> offered)
    {
        foreach (string name in names)
            if (name.Length > 0 && offered(name) && IndexOfTag(cb, name) < 0)
                cb.Items.Add(new ComboBoxItem { Tag = name, Content = name });
    }

    private void ShowSound(SimulatorSettings s)
    {
        SelectOrAddTag(AudioDeviceCb, s.AudioDevice, s.AudioDevice);
        SelectOrAddTag(AudioOutputModeCb, s.AudioOutputMode, s.AudioOutputMode);
        SelectOrAddTag(AudioHrtfCb, s.AudioHrtf, s.AudioHrtf);
        SelectOrAddTag(AudioHrtfProfileCb, s.AudioHrtfProfile, s.AudioHrtfProfile);
        SelectOrAddTag(AudioResamplerCb, s.AudioResampler, s.AudioResampler);
        SelectOrAddTag(AudioLimiterCb, s.AudioLimiter, s.AudioLimiter);
        string frequency = s.AudioFrequency.ToString(Invariant);
        SelectOrAddTag(AudioFrequencyCb, frequency, frequency + " Hz");
        AudioDopplerSlider.Value = s.AudioDoppler;
        AudioLowpassCb.IsChecked = s.AudioLowpass;
        AudioAirAbsorptionSlider.Value = s.AudioAirAbsorption;
    }

    private void CaptureSound(SimulatorSettings s)
    {
        s.AudioDevice = SelectedTag(AudioDeviceCb) ?? "";
        s.AudioOutputMode = SelectedTag(AudioOutputModeCb) ?? "auto";
        s.AudioHrtf = SelectedTag(AudioHrtfCb) ?? "auto";
        s.AudioHrtfProfile = SelectedTag(AudioHrtfProfileCb) ?? "";
        s.AudioResampler = SelectedTag(AudioResamplerCb) ?? "";
        s.AudioLimiter = SelectedTag(AudioLimiterCb) ?? "auto";
        s.AudioFrequency = TagInt(AudioFrequencyCb, 0);
        // A value the slider can't show (past its end, between its ticks) is kept by the
        // shown-unlike bookkeeping of the page until the slider is moved.
        s.AudioDoppler = AudioDopplerSlider.Value;
        s.AudioLowpass = IsChecked(AudioLowpassCb);
        s.AudioAirAbsorption = AudioAirAbsorptionSlider.Value;
    }
}
