# Runs the Deribit DVOL/skew collector once. Invoked hidden via run_hidden.vbs from
# APEX-DeribitCollector (scheduled task). Public read-only API (Deribit volatility index +
# whatever options_history.csv already holds on disk) -- no credentials, no order placement.
python C:\APEX\scratch\deribit_iv_skew_calculator.py
