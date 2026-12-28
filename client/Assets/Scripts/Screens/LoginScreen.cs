using System;
using System.Threading.Tasks;
using Chess.Protocol.Auth;
using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// The email code login: email, then the code, then a username for a new account.
    /// <see cref="LoginFlow"/> holds the rules; this only shows them and passes on the input.
    /// </summary>
    public sealed class LoginScreen : MonoBehaviour
    {
        private LoginFlow _flow;
        private TextMeshProUGUI _instruction;
        private TextMeshProUGUI _countdown;
        private TextMeshProUGUI _resendWait;
        private TextMeshProUGUI _message;
        private TMP_InputField _email;
        private TMP_InputField _code;
        private TMP_InputField _username;
        private Button _submit;
        private TextMeshProUGUI _submitText;
        private Button _changeEmail;
        private Button _resend;
        private string _notice;
        private LoginStep? _shownStep;
        private bool _wasBusy;

        private void Start()
        {
            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            HiveBackground.Create(canvas);
            var center = new Vector2(0.5f, 0.5f);
            var wide = new Vector2(1200f, 60f);

            UiFactory.CreateLabel(canvas, "Log in", 64f, center, new Vector2(0f, 330f), new Vector2(900f, 100f));
            _instruction = UiFactory.CreateLabel(canvas, "", 32f, center, new Vector2(0f, 210f), wide);
            // It repeats the typed address, which must not be read as formatting.
            _instruction.richText = false;

            // Only the field of the current step is shown.
            _email = CreateField(canvas, "Email", "Email address", AccountRules.MaxEmailLength);
            _code = CreateField(canvas, "Code", "6-digit code", AccountRules.CodeLength);
            _code.characterValidation = TMP_InputField.CharacterValidation.Digit;
            _username = CreateField(canvas, "Username", "Username", AccountRules.MaxUsernameLength);

            _countdown = UiFactory.CreateLabel(canvas, "", 32f, center, new Vector2(0f, 20f), wide);
            _submit = UiFactory.CreateButton(canvas, "Submit", center, new Vector2(0f, -70f), Submit);
            _submitText = _submit.GetComponentInChildren<TextMeshProUGUI>();
            _changeEmail = UiFactory.CreateButton(
                canvas, "Change email", center, new Vector2(-180f, -170f), ChangeEmail);
            _resend = UiFactory.CreateButton(canvas, "Send new code", center, new Vector2(180f, -170f), Resend);
            _resendWait = UiFactory.CreateLabel(canvas, "", 28f, center, new Vector2(0f, -240f), wide);
            _message = UiFactory.CreateLabel(
                canvas, "", 32f, center, new Vector2(0f, -340f), new Vector2(1400f, 120f));

            UiFactory.CreateButton(
                canvas, "Play offline", center, new Vector2(0f, -450f), AppFlow.Instance.PlayOffline);

            // It can repeat text from the configuration file.
            _message.richText = false;
            UiFactory.CreateVersionLabel(canvas);
            UiFactory.CreateExitButton(canvas);

            _notice = AppFlow.Instance.TakeLoginNotice();
            _flow = new LoginFlow(AppFlow.Instance.Auth);
            Render();
        }

        // Every frame, for the countdown.
        private void Update()
        {
            if (_flow != null) Render();
        }

        private void OnDestroy() => _flow?.Cancel();

        private TMP_InputField CreateField(RectTransform canvas, string name, string hint, int maxLength)
        {
            TMP_InputField field = UiFactory.CreateInputField(
                canvas, name, hint, new Vector2(0.5f, 0.5f), new Vector2(0f, 110f), new Vector2(700f, 70f));
            field.characterLimit = maxLength;
            // Enter does the same as the button.
            UnityAction<string> submit = _ => Submit();
            field.onSubmit.AddListener(submit);
            return field;
        }

        private void Submit()
        {
            // Enter reaches this even while the button is disabled; the flow ignores what is not allowed.
            if (_flow.Busy || AppFlow.Instance.ServerProblem != null) return;

            switch (_flow.Step)
            {
                case LoginStep.Email:
                    Run(async () =>
                    {
                        await _flow.SubmitEmailAsync(_email.text);
                        return null;
                    });
                    break;

                case LoginStep.Code:
                    Run(() => _flow.SubmitCodeAsync(_code.text));
                    break;

                case LoginStep.Username:
                    Run(() => _flow.SubmitUsernameAsync(_username.text));
                    break;
            }
        }

        private void Resend()
        {
            if (!_flow.CanResend) return;

            _code.text = "";
            Run(async () =>
            {
                await _flow.ResendAsync();
                return null;
            });
        }

        private void ChangeEmail()
        {
            _flow.ChangeEmail();
            _code.text = "";
            Render();
        }

        // "async void" is for Unity's events only. It catches everything, so nothing is lost.
        private async void Run(Func<Task<LoginResult>> action)
        {
            _notice = null;
            try
            {
                Task<LoginResult> running = action();
                Render();
                LoginResult login = await running;

                // The screen may have closed while waiting.
                if (this == null) return;

                // Focus the field again, also when the input was refused without a request.
                _shownStep = null;

                if (login != null)
                {
                    _flow.Cancel();
                    _flow = null;
                    AppFlow.Instance.LogIn(login);
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private void Render()
        {
            if (_flow == null) return;

            LoginStep step = _flow.Step;
            // Without a valid server address nothing can be sent, so the input stays disabled.
            string serverProblem = AppFlow.Instance.ServerProblem;
            bool busy = _flow.Busy || serverProblem != null;
            bool onEmail = step == LoginStep.Email;

            _email.gameObject.SetActive(onEmail);
            _code.gameObject.SetActive(step == LoginStep.Code);
            _username.gameObject.SetActive(step == LoginStep.Username);

            TMP_InputField current = onEmail ? _email : step == LoginStep.Code ? _code : _username;
            current.interactable = !busy;

            // Focus a field when it appears, and again after waiting for a reply.
            if (!busy && (_shownStep != step || _wasBusy))
            {
                current.ActivateInputField();
            }

            _shownStep = step;
            _wasBusy = busy;

            _instruction.text = onEmail ? "Enter your email address to get a login code."
                : step == LoginStep.Code ? "Enter the code sent to " + _flow.Email
                : "Choose the username for your new account.";

            _countdown.text = onEmail || !_flow.CodeUsable
                ? ""
                : "The code expires in " + LoginTexts.Countdown(_flow.CodeTimeLeft);

            _submitText.text = onEmail ? "Send code" : step == LoginStep.Code ? "Log in" : "Create account";
            _submit.interactable = !busy && (onEmail || _flow.CodeUsable);

            _changeEmail.gameObject.SetActive(!onEmail);
            _resend.gameObject.SetActive(!onEmail);
            _changeEmail.interactable = !busy;
            _resend.interactable = _flow.CanResend;
            _resendWait.text = onEmail || _flow.ResendWait == TimeSpan.Zero
                ? ""
                : "You can send a new code in " + LoginTexts.Wait(_flow.ResendWait);

            // The notice about the last login stays until the player does something.
            _message.text = serverProblem ?? _notice ?? _flow.Message;
        }
    }
}
